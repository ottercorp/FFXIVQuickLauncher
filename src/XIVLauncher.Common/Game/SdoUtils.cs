using Serilog;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.IO;
using DeviceId;
using System.Management;

namespace XIVLauncher.Common
{
    internal class SdoUtils
    {
        private static Lazy<string> deviceId = new(() => string.Join(":", GetMacAddress(), GetCPUId(), GetDiskSerialNumber()));

        public static string GetDeviceId()
        {
            return deviceId.Value;
        }

        public static string GetMD5(byte[] payload)
        {
            var check = MD5.Create();
            var md5Bytes = check.ComputeHash(payload);
            return BitConverter.ToString(md5Bytes).Replace("-", string.Empty).ToUpper();
        }

        private static string GetCPUId()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var processorId = new DeviceIdBuilder().OnLinux(linux => linux.AddCpuInfo()).ToString();
                return GetMD5(ASCIIEncoding.ASCII.GetBytes(processorId));
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                // return String.Empty;
                var processorId = new DeviceIdBuilder().OnMac(mac => mac.AddPlatformSerialNumber()).ToString();
                return GetMD5(ASCIIEncoding.ASCII.GetBytes(processorId));
            }

            var result = String.Empty;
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
                var macId = new DeviceIdBuilder().OnLinux(linux => linux.AddMachineId()).ToString();
                return GetMD5(ASCIIEncoding.ASCII.GetBytes(macId));
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                var macId = new DeviceIdBuilder().OnMac(mac => mac.AddPlatformSerialNumber().AddSystemDriveSerialNumber()).ToString();
                return GetMD5(ASCIIEncoding.ASCII.GetBytes(macId));
            }

            var result = String.Empty;
            try
            {
                var macAddress = WINGetAdaptersInfo.GetAdapters();
                return GetMD5(ASCIIEncoding.ASCII.GetBytes(macAddress));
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
                return new DeviceIdBuilder().OnLinux(linux => linux.AddMachineId()).ToString();
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                return new DeviceIdBuilder().OnMac(mac => mac.AddPlatformSerialNumber().AddSystemDriveSerialNumber()).ToString();
            }

            var result = String.Empty;
            try
            {
                return  WINGetAdaptersInfo.GetAdapters();
            }
            catch
            {
                Log.Error("Failed to get MacAddress");
            }
            return result;
        }

        public static string GetHostName()
        {
            // 给盛趣一些MacBook和SteamDick震撼
            // 不会返回一个 张二狗的MacBook吧？实名上网？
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
                return new DeviceIdBuilder().OnLinux(linux => linux.AddSystemDriveSerialNumber()).ToString();

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                return new DeviceIdBuilder().OnMac(mac => mac.AddSystemDriveSerialNumber()).ToString();

            try
            {
                ManagementObjectSearcher getPartitionsOnDisk = new
                    ManagementObjectSearcher("select * from Win32_DiskDrive");
                foreach (ManagementObject mo in getPartitionsOnDisk.Get())
                {
                    if (mo["Index"].ToString() != "0") continue;
                    return mo["SerialNumber"].ToString();
                }
            }
            catch
            {
                Log.Error("Failed to get DiskSerialNumber (raw)");
            }
            return string.Empty;
        }

        private static string GetDiskSerialNumber()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var diskId = new DeviceIdBuilder().OnLinux(linux => linux.AddSystemDriveSerialNumber()).ToString();
                return GetMD5(ASCIIEncoding.ASCII.GetBytes(diskId));
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                var diskId = new DeviceIdBuilder().OnMac(mac => mac.AddSystemDriveSerialNumber()).ToString();
                return GetMD5(ASCIIEncoding.ASCII.GetBytes(diskId));
            }

            var result = String.Empty;
            try
            {
                ManagementObjectSearcher getPartitionsOnDisk = new
                    ManagementObjectSearcher("select * from Win32_DiskDrive");

                string hardDiskID = "";
                foreach (ManagementObject mo in getPartitionsOnDisk.Get())
                {
                    if (mo["Index"].ToString() != "0") continue;
                    hardDiskID = mo["SerialNumber"].ToString();
                    break;
                }
                result = GetMD5(ASCIIEncoding.ASCII.GetBytes(hardDiskID));
            }
            catch
            {
                Log.Error("Failed to get DiskSerialNumber");
            }
            return result;
        }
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
            long structSize = Marshal.SizeOf(typeof(IP_ADAPTER_INFO));
            IntPtr pArray = Marshal.AllocHGlobal((int)new IntPtr(structSize));
            var macAddress = string.Empty;
            int ret = GetAdaptersInfo(pArray, ref structSize);
            if (ret == 111) // ERROR_BUFFER_OVERFLOW == 111
            {
                pArray = Marshal.ReAllocHGlobal(pArray, new IntPtr(structSize));
                ret = GetAdaptersInfo(pArray, ref structSize);
            } // if

            if (ret == 0)
            {
                // Call Succeeded
                var entry = Marshal.PtrToStructure<IP_ADAPTER_INFO>(pArray);
                var mac = new string[entry.AddressLength];
                for (int i = 0; i < entry.AddressLength; i++)
                {
                    mac[i] = $"{entry.Address[i]:X2}";
                }
                macAddress = string.Join("-", mac);
                Marshal.FreeHGlobal(pArray);
            } // if
            else
            {
                Marshal.FreeHGlobal(pArray);
                throw new InvalidOperationException("GetAdaptersInfo failed: " + ret);
            }
            return macAddress;
        } // GetAdapters
    }
}
