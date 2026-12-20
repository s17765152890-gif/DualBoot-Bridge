// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DualBootBridge
{
    // Only these small exit codes cross the UAC boundary. The worker cannot reboot.
    internal enum Result
    {
        Normal = 40, Mac = 41, Windows = 42,
        BadCommand = 60, NotAdmin, Profile, Disk, Volume, Binding, Marker, Changed,
        Permission, Io, Busy, Storage, Unexpected
    }

    internal sealed class GuardError : Exception
    {
        internal readonly Result Code;
        internal GuardError(Result code) : base(code.ToString()) { Code = code; }
        internal static void Require(bool valid, Result code)
        {
            if (!valid) throw new GuardError(code);
        }
    }

    internal sealed class Profile
    {
        public string DiskUUID { get; set; }
        public string MediaName { get; set; }
        public string VolumeName { get; set; }
        public ulong Size { get; set; }
        public ulong DriveSize { get; set; }
        public ulong PartitionMapPartitionOffset { get; set; }
        public Dictionary<string, string> hashes { get; set; }

        internal static readonly string[] Names = {
            "config.plist", "Drivers/OpenCanopy.efi", "DBMAP.BIN"
        };

        internal void Validate()
        {
            Guid id;
            GuardError.Require(Guid.TryParse(DiskUUID, out id) && id != Guid.Empty &&
                !String.IsNullOrWhiteSpace(MediaName) && !String.IsNullOrWhiteSpace(VolumeName) &&
                Size > 0 && Size < DriveSize && PartitionMapPartitionOffset > 0 &&
                PartitionMapPartitionOffset <= DriveSize - Size && hashes != null,
                Result.Profile);
            foreach (string name in Names)
            {
                string value;
                GuardError.Require(hashes.TryGetValue(name, out value) && value != null &&
                    Regex.IsMatch(value, @"\A[0-9A-Fa-f]{64}\z"), Result.Profile);
            }
        }

        internal static Profile Embedded()
        {
            // Never accept a profile path, drive letter, executable or file name from the caller.
            using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream("bridge.profile"))
            {
                GuardError.Require(input != null && input.Length < 16384, Result.Profile);
                using (var reader = new StreamReader(input, Encoding.UTF8))
                {
                    Profile p = new JavaScriptSerializer().Deserialize<Profile>(reader.ReadToEnd());
                    GuardError.Require(p != null, Result.Profile);
                    p.Validate();
                    return p;
                }
            }
        }
    }

    internal sealed class Requests
    {
        internal const string Marker = "DBNEXT.TXT";
        readonly Profile profile;
        readonly Func<string> locate;

        internal Requests(Profile profile, Func<string> locate)
        {
            profile.Validate();
            this.profile = profile;
            this.locate = locate;
        }

        // Same-directory rename works on FAT32. MOVEFILE_WRITE_THROUGH, no copy fallback.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string source, string dest, int flags);

        internal static string Hash(byte[] bytes)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        static byte[] ReadBounded(string path, int limit, Result failure)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                GuardError.Require(stream.Length > 0 && stream.Length <= limit, failure);
                byte[] data = new byte[(int)stream.Length];
                int n = 0;
                while (n < data.Length)
                {
                    int got = stream.Read(data, n, data.Length - n);
                    if (got == 0) throw new EndOfStreamException();
                    n += got;
                }
                return data;
            }
        }

        static void Plain(string path, bool directory, Result failure)
        {
            FileAttributes flags = File.GetAttributes(path);
            GuardError.Require((flags & FileAttributes.ReparsePoint) == 0 &&
                ((flags & FileAttributes.Directory) != 0) == directory, failure);
        }

        internal static void CheckMap(byte[] bytes)
        {
            GuardError.Require(bytes.Length == 40 &&
                Encoding.ASCII.GetString(bytes, 0, 8) == "DBMAP01\n", Result.Binding);
            byte[] a = new byte[16], b = new byte[16];
            Buffer.BlockCopy(bytes, 8, a, 0, 16);
            Buffer.BlockCopy(bytes, 24, b, 0, 16);
            GuardError.Require(new Guid(a) != Guid.Empty && new Guid(b) != Guid.Empty &&
                               new Guid(a) != new Guid(b), Result.Binding);
        }

        // Re-discover the partition and verify the entire binding at each boundary.
        string Verify(string expected)
        {
            string oc = locate();
            GuardError.Require(expected == null || String.Equals(expected, oc,
                StringComparison.OrdinalIgnoreCase), Result.Changed);
            try
            {
                Plain(oc, true, Result.Binding);
                Plain(Path.Combine(oc, "Drivers"), true, Result.Binding);
                foreach (string name in Profile.Names)
                {
                    string file = Path.Combine(oc, name.Replace('/', '\\'));
                    Plain(file, false, Result.Binding);
                    byte[] bytes = ReadBounded(file, 16 * 1024 * 1024, Result.Binding);
                    GuardError.Require(String.Equals(Hash(bytes), profile.hashes[name],
                        StringComparison.OrdinalIgnoreCase), Result.Binding);
                    if (name == "DBMAP.BIN") CheckMap(bytes);
                }
            }
            catch (FileNotFoundException) { throw new GuardError(Result.Binding); }
            catch (DirectoryNotFoundException) { throw new GuardError(Result.Binding); }
            return oc;
        }

        internal static Result Pending(string oc)
        {
            string file = Path.Combine(oc, Marker);
            try { Plain(file, false, Result.Marker); }
            catch (FileNotFoundException) { return Result.Normal; }
            string value = Encoding.ASCII.GetString(ReadBounded(file, 8, Result.Marker));
            if (value == "DB1:MAC\n") return Result.Mac;
            if (value == "DB1:WIN\n") return Result.Windows;
            throw new GuardError(Result.Marker);
        }

        internal static Result Target(string command)
        {
            if (command == "mac") return Result.Mac;
            if (command == "win") return Result.Windows;
            if (command == "clear") return Result.Normal;
            throw new GuardError(Result.BadCommand);
        }

        internal Result Run(string command)
        {
            bool status = command == "status";
            Result target = status ? Result.Normal : Target(command);
            string oc = Verify(null);
            Result before = Pending(oc);
            if (status) return before;
            string dest = Path.Combine(oc, Marker);
            if (before != target)
            {
                if (target == Result.Normal)
                {
                    GuardError.Require(Pending(Verify(oc)) == before, Result.Changed);
                    File.Delete(dest);
                }
                else
                {
                    byte[] bytes = Encoding.ASCII.GetBytes(target == Result.Mac ? "DB1:MAC\n" : "DB1:WIN\n");
                    string stage = Path.Combine(oc, "D" + Guid.NewGuid().ToString("N").Substring(0, 7) + ".TMP");
                    bool owned = false;
                    try
                    {
                        using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write,
                                   FileShare.None, 4096, FileOptions.WriteThrough))
                        {
                            owned = true;
                            output.Write(bytes, 0, bytes.Length);
                            output.Flush(true);
                        }
                        GuardError.Require(Hash(ReadBounded(stage, 8, Result.Io)) == Hash(bytes), Result.Io);
                        GuardError.Require(Pending(Verify(oc)) == before, Result.Changed);
                        if (!MoveFileEx(stage, dest, 8 | (before == Result.Normal ? 0 : 1)))
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        owned = false;
                    }
                    finally { if (owned) File.Delete(stage); }
                }
            }
            // All handles have closed. Resolve the volume again and reopen only for reading.
            Result after = Pending(Verify(oc));
            GuardError.Require(after == target, Result.Changed);
            return after;
        }
    }
}
