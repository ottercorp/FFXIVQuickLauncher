using Serilog;
using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text;

namespace XIVLauncher.Common
{
    internal partial class SdoUtils
    {
        private static readonly Lazy<string> deviceId = new(() => string.Join(":", GetMacAddress(), GetCPUId(), GetDiskSerialNumber()));

        public static string GetDeviceId()
        {
            return deviceId.Value;
        }

        public static string GetMD5(byte[] payload)
        {
            var md5Bytes = MD5.HashData(payload);
            return Convert.ToHexString(md5Bytes);
        }

        private static string GetCPUId()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var processorId = GetLinuxCpuInfo();
                return GetMD5(Encoding.ASCII.GetBytes(processorId));
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                var processorId = GetMacPlatformSerialNumber();
                return GetMD5(Encoding.ASCII.GetBytes(processorId));
            }

            var result = string.Empty;
            try
            {
                if (X86Base.IsSupported)
                {
                    var cpuinfoBuffer = new byte[0x30];
                    for (var i = 0; i < 3; i++)
                    {
                        var (eax, ebx, ecx, edx) = X86Base.CpuId(unchecked((int)0x80000002) + i, 0);
                        BinaryPrimitives.WriteInt32LittleEndian(cpuinfoBuffer.AsSpan(16 * i + 0, 4), eax);
                        BinaryPrimitives.WriteInt32LittleEndian(cpuinfoBuffer.AsSpan(16 * i + 4, 4), ebx);
                        BinaryPrimitives.WriteInt32LittleEndian(cpuinfoBuffer.AsSpan(16 * i + 8, 4), ecx);
                        BinaryPrimitives.WriteInt32LittleEndian(cpuinfoBuffer.AsSpan(16 * i + 12, 4), edx);
                    }
                    var validLength = cpuinfoBuffer.Length;
                    while (cpuinfoBuffer[validLength - 1] == '\0' && validLength > 1)
                    {
                        validLength--;
                    }
                    return GetMD5(cpuinfoBuffer.AsSpan(0, validLength).ToArray());
                }
            }
            catch
            {
                Log.Error("Failed to get CPU ID");
            }
            return result;
        }

        public static string GetMacAddress()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var macId = GetLinuxMachineId();
                return GetMD5(Encoding.ASCII.GetBytes(macId));
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                var macId = GetMacCompositeMachineId();
                return GetMD5(Encoding.ASCII.GetBytes(macId));
            }

            var result = string.Empty;
            try
            {
                var macAddress = WINGetAdaptersInfo.GetAdapters();
                return GetMD5(Encoding.ASCII.GetBytes(macAddress));
            }
            catch
            {
                Log.Error("Failed to get MacAddress");
            }
            return result;
        }

        public static string GetMac()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                return GetLinuxMachineId();
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                return GetMacCompositeMachineId();
            }

            var result = string.Empty;
            try
            {
                return WINGetAdaptersInfo.GetAdapters();
            }
            catch
            {
                Log.Error("Failed to get MacAddress");
            }
            return result;
        }

        public static string GetHostName()
        {
            return Environment.MachineName;
        }

        // epIp: first up, non-loopback IPv4 (mirrors sdo_device.get_local_ip / the capture's epIp).
        public static string GetLocalIp()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var addr in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr.Address))
                            return addr.Address.ToString();
                    }
                }
            }
            catch
            {
                Log.Error("Failed to get LocalIp");
            }
            return string.Empty;
        }

        // staticLogin's `mac` field is DeviceInfo_BuildLocalGuid = MD5(dashedMac + rawDiskSerial + computerName),
        // a single 32-hex-uppercase digest (verified against capture, e.g. 2A69943F66358ADAAED07684856B213B).
        // NOTE: this is NOT MD5(mac) (that is deviceId's first segment); the inputs are concatenated then hashed once.
        public static string BuildLocalGuid()
        {
            return GetMD5(Encoding.UTF8.GetBytes(GetMac() + GetDiskSerialRaw() + GetHostName()));
        }

        // Raw (un-hashed) system-disk serial, used by BuildLocalGuid. GetDiskSerialNumber() MD5s the same value.
        private static string GetDiskSerialRaw()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return GetLinuxSystemDriveSerial();

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                return GetMacSystemDriveSerial();

            try
            {
                return GetWindowsPhysicalDriveSerial();
            }
            catch
            {
                Log.Error("Failed to get DiskSerialNumber (raw)");
            }
            return string.Empty;
        }

        private static string GetDiskSerialNumber()
        {
            var raw = GetDiskSerialRaw();
            return string.IsNullOrEmpty(raw) ? string.Empty : GetMD5(Encoding.ASCII.GetBytes(raw));
        }

        private static string GetWindowsPhysicalDriveSerial()
        {
            const uint fileShareRead = 0x00000001;
            const uint fileShareWrite = 0x00000002;
            const uint openExisting = 3;
            const uint ioctlStorageQueryProperty = 0x002D1400;

            var handle = CreateFileW(
                @"\\.\PhysicalDrive0",
                0,
                fileShareRead | fileShareWrite,
                IntPtr.Zero,
                openExisting,
                0,
                IntPtr.Zero);

            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                return string.Empty;

            try
            {
                var query = new STORAGE_PROPERTY_QUERY
                {
                    PropertyId = 0, // StorageDeviceProperty
                    QueryType = 0,  // PropertyStandardQuery
                };

                var buffer = new byte[1024];
                if (!DeviceIoControl(
                    handle,
                    ioctlStorageQueryProperty,
                    ref query,
                    (uint)Marshal.SizeOf<STORAGE_PROPERTY_QUERY>(),
                    buffer,
                    (uint)buffer.Length,
                    out var bytesReturned,
                    IntPtr.Zero))
                {
                    return string.Empty;
                }

                if (bytesReturned < 28)
                    return string.Empty;

                var serialOffset = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(24, 4));
                if (serialOffset == 0 || serialOffset >= bytesReturned)
                    return string.Empty;

                var start = (int)serialOffset;
                var end = start;
                var limit = (int)bytesReturned;
                while (end < limit && buffer[end] != 0)
                    end++;

                return Encoding.ASCII.GetString(buffer, start, end - start).Trim();
            }
            finally
            {
                _ = CloseHandle(handle);
            }
        }

        private static string GetLinuxCpuInfo()
        {
            try
            {
                if (File.Exists("/proc/cpuinfo"))
                {
                    foreach (var line in File.ReadLines("/proc/cpuinfo"))
                    {
                        if (line.StartsWith("model name", StringComparison.OrdinalIgnoreCase) ||
                            line.StartsWith("Hardware", StringComparison.OrdinalIgnoreCase))
                        {
                            var sep = line.IndexOf(':');
                            if (sep >= 0 && sep + 1 < line.Length)
                                return line[(sep + 1)..].Trim();
                        }
                    }
                }
            }
            catch
            {
                // Ignore and fall back.
            }

            return Environment.MachineName;
        }

        private static string GetLinuxMachineId()
        {
            try
            {
                if (File.Exists("/etc/machine-id"))
                    return File.ReadAllText("/etc/machine-id").Trim();

                if (File.Exists("/var/lib/dbus/machine-id"))
                    return File.ReadAllText("/var/lib/dbus/machine-id").Trim();
            }
            catch
            {
                // Ignore and fall back.
            }

            return Environment.MachineName;
        }

        private static string GetLinuxSystemDriveSerial()
        {
            try
            {
                string[] candidates =
                {
                    "/sys/block/nvme0n1/device/serial",
                    "/sys/block/sda/device/serial",
                    "/sys/block/vda/device/serial",
                    "/sys/class/dmi/id/product_uuid",
                };

                foreach (var candidate in candidates)
                {
                    if (File.Exists(candidate))
                    {
                        var text = File.ReadAllText(candidate).Trim();
                        if (!string.IsNullOrEmpty(text))
                            return text;
                    }
                }
            }
            catch
            {
                // Ignore permission errors on DMI nodes.
            }

            return GetLinuxMachineId();
        }

        private static string GetMacPlatformSerialNumber()
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "/usr/sbin/ioreg",
                    Arguments = "-rd1 -c IOPlatformExpertDevice",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });

                if (process != null)
                {
                    var output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit(2000);

                    const string marker = "\"IOPlatformSerialNumber\" = \"";
                    var idx = output.IndexOf(marker, StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        var start = idx + marker.Length;
                        var end = output.IndexOf('"', start);
                        if (end > start)
                            return output[start..end];
                    }
                }
            }
            catch
            {
                // Ignore and fall back.
            }

            return Environment.MachineName;
        }

        private static string GetMacSystemDriveSerial()
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "/usr/sbin/diskutil",
                    Arguments = "info /",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });

                if (process != null)
                {
                    var output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit(2000);

                    foreach (var line in output.Split('\n'))
                    {
                        if (line.Contains("Volume UUID:", StringComparison.OrdinalIgnoreCase) ||
                            line.Contains("Disk / Partition UUID:", StringComparison.OrdinalIgnoreCase))
                        {
                            var idx = line.IndexOf(':');
                            if (idx >= 0 && idx + 1 < line.Length)
                            {
                                var value = line[(idx + 1)..].Trim();
                                if (!string.IsNullOrEmpty(value))
                                    return value;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore and fall back.
            }

            return GetMacPlatformSerialNumber();
        }

        private static string GetMacCompositeMachineId()
        {
            return $"{GetMacPlatformSerialNumber()}:{GetMacSystemDriveSerial()}";
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct STORAGE_PROPERTY_QUERY
        {
            public uint PropertyId;
            public uint QueryType;
            public uint AdditionalParameters;
        }

        [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        private static partial IntPtr CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool DeviceIoControl(
            IntPtr hDevice,
            uint dwIoControlCode,
            ref STORAGE_PROPERTY_QUERY lpInBuffer,
            uint nInBufferSize,
            [Out] byte[] lpOutBuffer,
            uint nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CloseHandle(IntPtr hObject);
    }

    internal class WINGetAdaptersInfo
    {
        [DllImport("iphlpapi.dll")]
        private static extern int GetAdaptersInfo(IntPtr pAdapterInfo, ref Int64 pBufOutLen);

        [StructLayout(LayoutKind.Sequential)]
        private struct IP_ADDRESS_STRING
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)]
            public string Address;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IP_ADDR_STRING
        {
            public IntPtr Next;
            public IP_ADDRESS_STRING IpAddress;
            public IP_ADDRESS_STRING IpMask;
            public Int32 Context;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IP_ADAPTER_INFO
        {
            public IntPtr Next;
            public Int32 ComboIndex;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256 + 4)]
            public string AdapterName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128 + 4)]
            public string AdapterDescription;
            public UInt32 AddressLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
            public byte[] Address;
            public Int32 Index;
            public UInt32 Type;
            public UInt32 DhcpEnabled;
            public IntPtr CurrentIpAddress;
            public IP_ADDR_STRING IpAddressList;
            public IP_ADDR_STRING GatewayList;
            public IP_ADDR_STRING DhcpServer;
            public bool HaveWins;
            public IP_ADDR_STRING PrimaryWinsServer;
            public IP_ADDR_STRING SecondaryWinsServer;
            public Int32 LeaseObtained;
            public Int32 LeaseExpires;
        }

        public static string GetAdapters()
        {
            long structSize = Marshal.SizeOf<IP_ADAPTER_INFO>();
            IntPtr pArray = Marshal.AllocHGlobal((int)new IntPtr(structSize));
            var macAddress = string.Empty;
            int ret = GetAdaptersInfo(pArray, ref structSize);
            if (ret == 111) // ERROR_BUFFER_OVERFLOW == 111
            {
                pArray = Marshal.ReAllocHGlobal(pArray, new IntPtr(structSize));
                ret = GetAdaptersInfo(pArray, ref structSize);
            }

            if (ret == 0)
            {
                var entry = Marshal.PtrToStructure<IP_ADAPTER_INFO>(pArray);
                var mac = new string[entry.AddressLength];
                for (int i = 0; i < entry.AddressLength; i++)
                {
                    mac[i] = $"{entry.Address[i]:X2}";
                }
                macAddress = string.Join("-", mac);
                Marshal.FreeHGlobal(pArray);
            }
            else
            {
                Marshal.FreeHGlobal(pArray);
                throw new InvalidOperationException("GetAdaptersInfo failed: " + ret);
            }
            return macAddress;
        }
    }
}
