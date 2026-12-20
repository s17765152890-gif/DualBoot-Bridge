// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DualBootBridge
{
    internal static class WindowsTests
    {
        static int checks;
        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            ++checks;
        }

        static void Reject(Result code, Action attempt)
        {
            try { attempt(); }
            catch (GuardError e) { Check(e.Code == code, "Wrong rejection: " + e); return; }
            throw new InvalidOperationException("Expected refusal " + code);
        }

        static Profile Fake()
        {
            return new Profile { DiskUUID = Guid.NewGuid().ToString(), VolumeName = "TEST",
                MediaName = "Test NVMe", Size = 32UL << 20, DriveSize = 1UL << 30,
                PartitionMapPartitionOffset = 1048576, hashes = new Dictionary<string,string>() };
        }

        static void Policy()
        {
            Profile p = Fake();
            var disk = new Partition {
                Root = @"\\?\Volume{" + Guid.NewGuid() + @"}\", Id = new Guid(p.DiskUUID),
                Type = Partition.EspType, Size = p.Size, Number = 4, Offset = p.PartitionMapPartitionOffset,
                Model = p.MediaName, DiskSize = p.DriveSize, Bus = 17, Disk = 11, Gpt = true
            };
            disk.Check(p);
            disk.CheckVolume(p, "TEST", "FAT32", 11, disk.Offset, disk.Size);
            Check(!Partition.IsVolumePath(@"Z:\") && !Partition.IsVolumePath(disk.Root+"EFI") &&
                  !Partition.IsVolumePath(@"\\.\PhysicalDrive0"), "wrong namespace");
            disk.Unsafe = true; Reject(Result.Disk, () => disk.Check(p)); disk.Unsafe = false;
            disk.Type = Guid.NewGuid(); Reject(Result.Disk, () => disk.Check(p)); disk.Type = Partition.EspType;
            disk.Id = Guid.NewGuid(); Reject(Result.Disk, () => disk.Check(p)); disk.Id = new Guid(p.DiskUUID);
            disk.Bus = 7; Reject(Result.Disk, () => disk.Check(p)); disk.Bus = 17;
            disk.Offset++; Reject(Result.Disk, () => disk.Check(p)); disk.Offset--;
            disk.DiskSize++; Reject(Result.Disk, () => disk.Check(p)); disk.DiskSize--;
            disk.Size++; Reject(Result.Disk, () => disk.Check(p)); disk.Size--;
            disk.Model = "another"; Reject(Result.Disk, () => disk.Check(p)); disk.Model = p.MediaName;
            Reject(Result.Volume, () => disk.CheckVolume(p, "OTHER", "FAT32", 11, disk.Offset, disk.Size));
            Reject(Result.Volume, () => disk.CheckVolume(p, "TEST", "NTFS", 11, disk.Offset, disk.Size));
            Reject(Result.Volume, () => disk.CheckVolume(p, "TEST", "FAT32", 12, disk.Offset, disk.Size));
            Reject(Result.Volume, () => disk.CheckVolume(p, "TEST", "FAT32", 11, 1, disk.Size));
            Reject(Result.Volume, () => disk.CheckVolume(p, "TEST", "FAT32", 11, disk.Offset, 1));
            Reject(Result.Profile, () => p.Validate());
            Console.WriteLine("PASS disk identity, volume path, geometry, physical extent");
        }

        static void Files(string root)
        {
            Profile p = Fake();
            Directory.CreateDirectory(Path.Combine(root, "Drivers"));
            byte[] map = Encoding.ASCII.GetBytes("DBMAP01\n").Concat(Guid.NewGuid().ToByteArray())
                .Concat(Guid.NewGuid().ToByteArray()).ToArray();
            foreach (var name in Profile.Names)
            {
                byte[] data = name == "DBMAP.BIN" ? map : Encoding.ASCII.GetBytes(name);
                File.WriteAllBytes(Path.Combine(root, name), data);
                p.hashes.Add(name, Requests.Hash(data));
            }
            string file = Path.Combine(root, Requests.Marker);
            var request = new Requests(p, () => root);
            Check(request.Run("status") == Result.Normal, "initial");
            Reject(Result.BadCommand, () => request.Run("restart"));
            foreach (var dest in new[] { "mac", "win", "win", "mac" })
            {
                Check(request.Run(dest) == Requests.Target(dest), "write " + dest);
                Check(File.ReadAllBytes(file).SequenceEqual(Encoding.ASCII.GetBytes("DB1:" +
                      dest.ToUpperInvariant() + "\n")), "exact token");
                Check(request.Run("status") == Requests.Target(dest), "read back " + dest);
            }
            int n = 0;
            var changed = new Requests(p, () => ++n == 1 ? root : root + "-other");
            Reject(Result.Changed, () => changed.Run("win"));
            Check(request.Run("status") == Result.Mac, "identity change preserves old marker");
            Check(Directory.GetFiles(root, "*.TMP").Length == 0, "temp cleanup");
            n = 0;
            var competing = new Requests(p, () => {
                if (++n == 2) File.Delete(file);
                return root;
            });
            Reject(Result.Changed, () => competing.Run("win"));
            Check(!File.Exists(file), "concurrent deletion");
            request.Run("win");
            foreach (string name in Profile.Names)
            {
                string f = Path.Combine(root, name);
                byte[] original = File.ReadAllBytes(f);
                File.WriteAllBytes(f, new byte[] { 1 });
                Reject(Result.Binding, () => request.Run("clear"));
                Reject(Result.Binding, () => request.Run("mac"));
                Check(Requests.Pending(root) == Result.Windows, "changed binding");
                File.WriteAllBytes(f, original);
            }
            Check(request.Run("clear") == Result.Normal && !File.Exists(file), "cancel");
            Check(request.Run("clear") == Result.Normal, "empty cancel");
            foreach (string invalid in new[] { "", "DB1:MAC\r\n", "DB1:WIN", "\uFEFFDB1:WIN\n", "DB1:XYZ\n" })
            {
                var data = Encoding.UTF8.GetBytes(invalid);
                File.WriteAllBytes(file, data);
                foreach (var op in new[] { "status", "win", "mac", "clear" })
                    Reject(Result.Marker, () => request.Run(op));
                Check(File.ReadAllBytes(file).SequenceEqual(data), "unknown marker untouched");
            }
            File.Delete(file);
            Directory.CreateDirectory(file);
            Reject(Result.Marker, () => request.Run("mac"));
            Directory.Delete(file);
            Buffer.BlockCopy(map, 8, map, 24, 16);
            Reject(Result.Binding, () => Requests.CheckMap(map));
            Array.Clear(map, 8, 16);
            Reject(Result.Binding, () => Requests.CheckMap(map));
            Console.WriteLine("PASS exact requests, replacement, guards, cleanup, invalid markers and races");
        }

        static void Actions()
        {
            const string uri = "dualbootbridge://restart/macos";
            Check(Workflow.IsMacLink(new[] { "--open", uri }), "exact macOS confirmation link");
            foreach (var args in new[] { new string[0], new[] { "--open" }, new[] { uri },
                    new[] { "--worker", uri }, new[] { "--open", uri, "--worker" },
                    new[] { "--open", uri + "?confirm=1" }, new[] { "--open", uri + "#x" },
                    new[] { "--open", uri + "/.." }, new[] { "--open", "dualbootbridge://restart/windows" },
                    new[] { "--open", "file:///start" } })
                Check(!Workflow.IsMacLink(args), "unexpected link or argument");
            int writes = 0, restarts = 0;
            Func<string,Result> worker = op => { writes++; return op=="status" ? Result.Mac : Requests.Target(op); };
            Action restart = () => restarts++;
            foreach (var op in new[] { Choice.RestartMac, Choice.RestartWindows })
            {
                Check(Workflow.Run(op, () => false, worker, restart) == null, "declined");
                Check(Workflow.Run(op, () => true, _ => Result.Io, restart) == Result.Io, "failure");
                Check(Workflow.Run(op, () => true, _ => Result.Normal, restart) == Result.Changed, "mismatch");
            }
            Check(writes == 0 && restarts == 0, "no restart on cancel or error");
            foreach (var op in new[] { Choice.NextMac, Choice.NextWindows, Choice.Status, Choice.Clear })
                Workflow.Run(op, () => { throw new Exception("Not an immediate action"); }, worker, restart);
            Check(writes == 4 && restarts == 0, "non-restart commands");
            Check(Workflow.Run(Choice.RestartMac, () => true, worker, restart) == Result.Mac, "Mac restart");
            Check(Workflow.Run(Choice.RestartWindows, () => true, worker, restart) == Result.Windows, "Windows restart");
            Check(restarts == 2 && writes == 6, "mock restarts");
            Console.WriteLine("PASS six action routes with a fake restart callback only");
        }

        public static int Main()
        {
            BootRuntime.Configure();
            Policy();
            Actions();
            string root = Path.Combine(Path.GetTempPath(), "DualBoot-Test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try { Files(root); }
            finally
            {
                foreach (string name in Profile.Names) File.Delete(Path.Combine(root, name));
                if (File.Exists(Path.Combine(root, Requests.Marker))) File.Delete(Path.Combine(root, Requests.Marker));
                if (Directory.Exists(Path.Combine(root, "Drivers"))) Directory.Delete(Path.Combine(root, "Drivers"));
                Directory.Delete(root);
            }
            Console.WriteLine("PASS {0} checks, no EFI or reboot calls", checks);
            return 0;
        }
    }
}
