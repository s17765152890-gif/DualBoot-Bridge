// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DualBootBridge
{
    internal sealed class Partition
    {
        internal static readonly Guid EspType = new Guid("c12a7328-f81f-11d2-ba4b-00a0c93ec93b");
        internal Guid Id, Type;
        internal uint Disk, Number;
        internal ulong Offset, Size, DiskSize;
        internal string Model, Root;
        internal bool Unsafe, Gpt;
        internal ushort Bus;

        internal void Check(Profile profile)
        {
            GuardError.Require(Id == new Guid(profile.DiskUUID) && Type == EspType &&
                Number > 0 && Offset == profile.PartitionMapPartitionOffset && Size == profile.Size &&
                Gpt && !Unsafe && DiskSize == profile.DriveSize &&
                String.Equals(Model, profile.MediaName, StringComparison.Ordinal) &&
                (Bus == 17 || Bus == 11), Result.Disk); // NVMe / SATA
            GuardError.Require(IsVolumePath(Root), Result.Volume);
        }

        internal static bool IsVolumePath(string path)
        {
            return path != null && Regex.IsMatch(path,
                @"\A\\\\\?\\Volume\{[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12}\}\\\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        internal void CheckVolume(Profile p, string label, string fs, uint disk, ulong offset, ulong length)
        {
            GuardError.Require(fs == "FAT32" && label == p.VolumeName && disk == Disk &&
                offset == Offset && length == Size, Result.Volume);
        }
    }

    internal static class Storage
    {
        const string Scope = @"\\.\root\Microsoft\Windows\Storage";

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool GetVolumeInformation(string path, StringBuilder label, int capacity, out uint serial,
            out uint maxPart, out uint flags, StringBuilder fs, int fsCapacity);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
            uint mode, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle file, uint command, IntPtr input, int inputSize,
            [Out] byte[] output, int length, out int returned, IntPtr async);

        static bool Protected(ManagementBaseObject item)
        {
            return Convert.ToBoolean(item["IsBoot"]) || Convert.ToBoolean(item["IsSystem"]) ||
                   Convert.ToBoolean(item["IsOffline"]) || Convert.ToBoolean(item["IsReadOnly"]);
        }

        static Partition Discover(Profile profile)
        {
            var match = new List<Partition>();
            using (var search = new ManagementObjectSearcher(Scope,
                "SELECT Guid,GptType,DiskNumber,PartitionNumber,Offset,Size,AccessPaths,IsBoot,IsSystem,IsOffline,IsReadOnly FROM MSFT_Partition"))
            using (var list = search.Get())
            {
                foreach (ManagementObject part in list)
                using (part)
                {
                    Guid id;
                    if (!Guid.TryParse(part["Guid"] as string, out id) || id != new Guid(profile.DiskUUID)) continue;
                    var found = new Partition {
                        Id = id, Type = new Guid((string)part["GptType"]),
                        Number = (uint)part["PartitionNumber"], Disk = (uint)part["DiskNumber"],
                        Offset = (ulong)part["Offset"], Size = (ulong)part["Size"], Unsafe = Protected(part)
                    };
                    foreach (string path in (part["AccessPaths"] as string[]) ?? new string[0])
                    {
                        // No drive letter or other existing user mount is allowed.
                        GuardError.Require(found.Root == null && Partition.IsVolumePath(path), Result.Volume);
                        found.Root = path;
                    }
                    match.Add(found);
                }
            }
            GuardError.Require(match.Count == 1, Result.Disk);
            Partition chosen = match[0];
            using (var search = new ManagementObjectSearcher(Scope,
                "SELECT Number,Size,FriendlyName,BusType,PartitionStyle,IsBoot,IsSystem,IsOffline,IsReadOnly,HealthStatus FROM MSFT_Disk WHERE Number=" + chosen.Disk))
            using (var list = search.Get())
            {
                GuardError.Require(list.Count == 1, Result.Disk);
                foreach (ManagementObject drive in list)
                using (drive)
                {
                    chosen.Model = ((string)drive["FriendlyName"]).Trim();
                    chosen.DiskSize = (ulong)drive["Size"];
                    chosen.Gpt = Convert.ToUInt16(drive["PartitionStyle"]) == 2;
                    chosen.Bus = Convert.ToUInt16(drive["BusType"]);
                    chosen.Unsafe |= Protected(drive) || Convert.ToUInt16(drive["HealthStatus"]) != 0;
                }
            }
            chosen.Check(profile);
            return chosen;
        }

        internal static string Locate(Profile profile)
        {
            Partition part = Discover(profile);
            // Reuse the volume GUID path. No drive letters or mount points are created.
            var label = new StringBuilder(261);
            var fs = new StringBuilder(261);
            uint serial, maxLength, flags;
            GuardError.Require(GetVolumeInformation(part.Root, label, 261, out serial, out maxLength, out flags, fs, 261),
                Result.Volume);
            // Query the exact physical extent, without raw read/write access to the volume.
            using (var handle = CreateFile(part.Root.TrimEnd('\\'), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                int returned;
                byte[] data = new byte[32];
                GuardError.Require(!handle.IsInvalid && DeviceIoControl(handle, 0x00560000,
                    IntPtr.Zero, 0, data, data.Length, out returned, IntPtr.Zero) &&
                    returned == data.Length && BitConverter.ToUInt32(data, 0) == 1, Result.Volume);
                part.CheckVolume(profile, label.ToString(), fs.ToString(), BitConverter.ToUInt32(data, 8),
                                 BitConverter.ToUInt64(data, 16), BitConverter.ToUInt64(data, 24));
            }
            return part.Root + @"EFI\OC";
        }

        internal static bool IsAdmin()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        internal static Result Execute(string command)
        {
            try
            {
                if (!IsAdmin()) return Result.NotAdmin;
                if (command != "status") Requests.Target(command);
                Profile profile = Profile.Embedded();
                bool owner;
                using (var gate = new Mutex(true, @"Global\DualBootBridge.Worker." +
                       new Guid(profile.DiskUUID).ToString("N"), out owner))
                {
                    if (!owner) return Result.Busy;
                    try { return new Requests(profile, () => Locate(profile)).Run(command); }
                    finally { gate.ReleaseMutex(); }
                }
            }
            catch (GuardError e) { return e.Code; }
            catch (UnauthorizedAccessException) { return Result.Permission; }
            catch (IOException) { return Result.Io; }
            catch (System.ComponentModel.Win32Exception) { return Result.Io; }
            catch (ManagementException) { return Result.Storage; }
            catch (Exception) { return Result.Unexpected; }
        }
    }
}
