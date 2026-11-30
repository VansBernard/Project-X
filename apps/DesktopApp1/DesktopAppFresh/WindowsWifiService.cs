using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml.Linq;

namespace DesktopAppFresh;

internal sealed record WifiNetwork(
    Guid InterfaceId,
    string Name,
    string ProfileName,
    bool IsSecured,
    bool IsConnected,
    bool IsConnectable,
    uint SignalQuality,
    uint AuthenticationAlgorithm,
    uint CipherAlgorithm)
{
    public string Detail => IsConnected ? "Connected" : IsSecured ? (string.IsNullOrWhiteSpace(ProfileName) ? "Password required" : "Saved network") : "Open network";
    public string SignalText => $"{SignalQuality}%";
}

internal static class WindowsWifiService
{
    private const uint WlanClientVersion = 2;
    private const uint WlanAvailableNetworkConnected = 0x00000001;
    private const uint WlanProfileUser = 0x00000002;
    private const uint WlanConnectionModeProfile = 0;
    private const uint Dot11BssTypeInfrastructure = 1;
    private const uint Dot11AuthWpaPsk = 4;
    private const uint Dot11AuthWpa2Psk = 7;
    private const uint Dot11AuthWpa3Sae = 8;
    private const uint Dot11CipherTkip = 2;
    private const uint Dot11CipherCcmp = 4;
    private const uint Dot11CipherGcmp = 8;
    private const uint ErrorBusy = 170;

    public static IReadOnlyList<WifiNetwork> GetAvailableNetworks()
    {
        var result = new List<WifiNetwork>();
        var status = WlanOpenHandle(WlanClientVersion, IntPtr.Zero, out _, out var client);
        ThrowIfFailed(status);

        try
        {
            ThrowIfFailed(WlanEnumInterfaces(client, IntPtr.Zero, out var interfacesPointer));
            try
            {
                var interfaceCount = unchecked((uint)Marshal.ReadInt32(interfacesPointer));
                var interfaceOffset = Marshal.SizeOf<WlanInterfaceListHeader>();
                var interfaceSize = Marshal.SizeOf<WlanInterfaceInfo>();
                for (var i = 0; i < interfaceCount; i++)
                {
                    var interfaceInfo = Marshal.PtrToStructure<WlanInterfaceInfo>(IntPtr.Add(interfacesPointer, interfaceOffset + i * interfaceSize));
                    if (interfaceInfo.State == 0) continue; // wlan_interface_state_not_ready

                    var interfaceId = interfaceInfo.InterfaceGuid;
                    var scanStatus = WlanScan(client, ref interfaceId, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if (scanStatus != 0 && scanStatus != ErrorBusy) ThrowIfFailed(scanStatus);
                    Thread.Sleep(1400);

                    if (WlanGetAvailableNetworkList(client, ref interfaceId, 0, IntPtr.Zero, out var networksPointer) != 0)
                    {
                        continue;
                    }

                    try
                    {
                        var networkCount = unchecked((uint)Marshal.ReadInt32(networksPointer));
                        var networkOffset = Marshal.SizeOf<WlanNetworkListHeader>();
                        var networkSize = Marshal.SizeOf<WlanAvailableNetwork>();
                        for (var networkIndex = 0; networkIndex < networkCount; networkIndex++)
                        {
                            var network = Marshal.PtrToStructure<WlanAvailableNetwork>(IntPtr.Add(networksPointer, networkOffset + networkIndex * networkSize));
                            if (network.Ssid.Length == 0 || network.Ssid.Length > 32) continue;
                            var name = Encoding.UTF8.GetString(network.Ssid.Bytes, 0, (int)network.Ssid.Length);
                            if (string.IsNullOrWhiteSpace(name)) continue;
                            result.Add(new WifiNetwork(
                                interfaceInfo.InterfaceGuid,
                                name,
                                network.ProfileName?.TrimEnd('\0') ?? string.Empty,
                                network.SecurityEnabled,
                                (network.Flags & WlanAvailableNetworkConnected) != 0,
                                network.NetworkConnectable,
                                Math.Min(network.SignalQuality, 100),
                                network.DefaultAuthAlgorithm,
                                network.DefaultCipherAlgorithm));
                        }
                    }
                    finally
                    {
                        WlanFreeMemory(networksPointer);
                    }
                }
            }
            finally
            {
                WlanFreeMemory(interfacesPointer);
            }
        }
        finally
        {
            WlanCloseHandle(client, IntPtr.Zero);
        }

        return result
            .GroupBy(network => $"{network.InterfaceId:N}:{network.Name}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(network => network.IsConnected).ThenByDescending(network => network.SignalQuality).First())
            .OrderByDescending(network => network.IsConnected)
            .ThenByDescending(network => network.SignalQuality)
            .ToArray();
    }

    public static void Connect(WifiNetwork network, string? password)
    {
        if (!network.IsConnectable)
        {
            throw new InvalidOperationException("Windows reports that this Wi-Fi network cannot be joined right now.");
        }

        var status = WlanOpenHandle(WlanClientVersion, IntPtr.Zero, out _, out var client);
        ThrowIfFailed(status);
        try
        {
            var interfaceId = network.InterfaceId;
            var profileName = string.IsNullOrWhiteSpace(network.ProfileName) ? network.Name : network.ProfileName;
            if (string.IsNullOrWhiteSpace(network.ProfileName))
            {
                var profileXml = BuildProfileXml(network, password ?? string.Empty);
                ThrowIfFailed(WlanSetProfile(client, ref interfaceId, WlanProfileUser, profileXml, null, true, IntPtr.Zero, out var reason));
                if (reason != 0)
                {
                    throw new InvalidOperationException($"Windows rejected the Wi-Fi profile (code {reason}).");
                }
            }

            var parameters = new WlanConnectionParameters
            {
                ConnectionMode = WlanConnectionModeProfile,
                Profile = profileName,
                BssType = Dot11BssTypeInfrastructure,
                Flags = 0
            };
            ThrowIfFailed(WlanConnect(client, ref interfaceId, ref parameters, IntPtr.Zero));
        }
        finally
        {
            WlanCloseHandle(client, IntPtr.Zero);
        }
    }

    public static void Disconnect(WifiNetwork network)
    {
        var status = WlanOpenHandle(WlanClientVersion, IntPtr.Zero, out _, out var client);
        ThrowIfFailed(status);
        try
        {
            var interfaceId = network.InterfaceId;
            ThrowIfFailed(WlanDisconnect(client, ref interfaceId, IntPtr.Zero));
        }
        finally
        {
            WlanCloseHandle(client, IntPtr.Zero);
        }
    }

    private static string BuildProfileXml(WifiNetwork network, string password)
    {
        XNamespace ns = "http://www.microsoft.com/networking/WLAN/profile/v1";
        var ssid = new XElement(ns + "SSID", new XElement(ns + "name", network.Name));
        var security = new XElement(ns + "security",
            new XElement(ns + "authEncryption",
                new XElement(ns + "authentication", network.IsSecured ? GetAuthenticationName(network.AuthenticationAlgorithm) : "open"),
                new XElement(ns + "encryption", network.IsSecured ? GetEncryptionName(network.CipherAlgorithm) : "none"),
                new XElement(ns + "useOneX", "false")));

        if (network.IsSecured)
        {
            if (string.IsNullOrWhiteSpace(password))
            {
                throw new InvalidOperationException("Enter the Wi-Fi password to connect to this network.");
            }

            if (network.AuthenticationAlgorithm is not (Dot11AuthWpaPsk or Dot11AuthWpa2Psk or Dot11AuthWpa3Sae))
            {
                throw new InvalidOperationException("This Wi-Fi security type is not supported by the in-app connection screen.");
            }

            security.Add(new XElement(ns + "sharedKey",
                new XElement(ns + "keyType", "passPhrase"),
                new XElement(ns + "protected", "false"),
                new XElement(ns + "keyMaterial", password)));
        }

        var profile = new XDocument(
            new XElement(ns + "WLANProfile",
                new XElement(ns + "name", network.Name),
                new XElement(ns + "SSIDConfig", ssid),
                new XElement(ns + "connectionType", "ESS"),
                new XElement(ns + "connectionMode", "manual"),
                new XElement(ns + "MSM", security)));
        return profile.ToString(SaveOptions.DisableFormatting);
    }

    private static string GetAuthenticationName(uint algorithm) => algorithm switch
    {
        Dot11AuthWpaPsk => "WPAPSK",
        Dot11AuthWpa2Psk => "WPA2PSK",
        Dot11AuthWpa3Sae => "WPA3SAE",
        _ => throw new InvalidOperationException("This Wi-Fi security type is not supported by the in-app connection screen.")
    };

    private static string GetEncryptionName(uint algorithm) => algorithm switch
    {
        Dot11CipherTkip => "TKIP",
        Dot11CipherCcmp => "AES",
        Dot11CipherGcmp => "GCMP",
        _ => throw new InvalidOperationException("This Wi-Fi encryption type is not supported by the in-app connection screen.")
    };

    private static void ThrowIfFailed(uint status)
    {
        if (status != 0) throw new Win32Exception((int)status);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanInterfaceListHeader { public uint NumberOfItems; public uint Index; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanInterfaceInfo
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
        public int State;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanNetworkListHeader { public uint NumberOfItems; public uint Index; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Dot11Ssid
    {
        public uint Length;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Bytes;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanAvailableNetwork
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string ProfileName;
        public Dot11Ssid Ssid;
        public int BssType;
        public uint NumberOfBssids;
        [MarshalAs(UnmanagedType.Bool)] public bool NetworkConnectable;
        public uint NotConnectableReason;
        public uint NumberOfPhyTypes;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public uint[] PhyTypes;
        [MarshalAs(UnmanagedType.Bool)] public bool MorePhyTypes;
        public uint SignalQuality;
        [MarshalAs(UnmanagedType.Bool)] public bool SecurityEnabled;
        public uint DefaultAuthAlgorithm;
        public uint DefaultCipherAlgorithm;
        public uint Flags;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanConnectionParameters
    {
        public uint ConnectionMode;
        [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
        public IntPtr Ssid;
        public IntPtr DesiredBssidList;
        public uint BssType;
        public uint Flags;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetAvailableNetworkList(IntPtr clientHandle, ref Guid interfaceGuid, uint flags, IntPtr reserved, out IntPtr availableNetworkList);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanScan(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr dot11Ssid, IntPtr ieData, IntPtr reserved);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint WlanSetProfile(IntPtr clientHandle, ref Guid interfaceGuid, uint flags, string profileXml, string? securityDescriptor, bool overwrite, IntPtr reserved, out uint reasonCode);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanConnect(IntPtr clientHandle, ref Guid interfaceGuid, ref WlanConnectionParameters connectionParameters, IntPtr reserved);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanDisconnect(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr reserved);
    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
}
