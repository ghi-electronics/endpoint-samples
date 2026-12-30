// The network, as the board brought it up at boot (/config/network.json,
// "enableAtBoot"): the app does not set it up, it only looks whether there is
// an address (NetworkController, GHIElectronics.Endpoint.Devices.Network).
// One thing it does do: a USB WiFi adapter that drops off and comes back joins
// the WiFi again by itself, but nothing asks for its address again: Renew does.

using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using GHIElectronics.Endpoint.Devices.Network;

namespace Chatbot;

internal static class Network {
    private static readonly (NetworkType Type, string Name)[] Interfaces = { (NetworkType.Ethernet, "Ethernet"), (NetworkType.Wifi, "WiFi") };

    /// <summary>True when Ethernet or WiFi has an address</summary>
    public static bool IsConnected => Interfaces.Any(i => Address(i.Type) is not null);

    private static bool hadAddress;       // until then the board is still bringing it up: hands off
    private static long lastRenew = -60_000;

    /// <summary>The network was there and has no address now: asks for one again (DHCP), at most every 10 s</summary>
    public static void Renew() {
        if (!hadAddress || Environment.TickCount64 - lastRenew < 10_000) {
            return;
        }
        foreach (var (type, name) in Interfaces) {
            try {
                var controller = NetworkController.FromType(type);
                if (!controller.IsPresent || !controller.IsConnected || Address(type) is not null) {
                    continue;
                }
                lastRenew = Environment.TickCount64;
                Log.Write($"{name} is back without an address: asking for one");
                var pidFile = $"/var/run/udhcpc.{controller.Name}.pid";    // the one started at boot
                if (File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile), out var pid) &&
                    File.Exists($"/proc/{pid}/comm") && File.ReadAllText($"/proc/{pid}/comm").Trim() == "udhcpc") {
                    using var old = Process.GetProcessById(pid);
                    old.Kill();     // it still waits for the adapter that went away
                }
                using var dhcp = Process.Start("/sbin/udhcpc", new[] { "-i", controller.Name, "-p", pidFile, "-b" });
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception) {
                Log.Write($"{name}: {e.Message}");
            }
        }
    }

    /// <summary>What the board is connected with: "Ethernet 10.0.0.5", "WiFi 10.0.0.6" or "No network"</summary>
    public static string Describe() {
        foreach (var (type, name) in Interfaces) {
            if (Address(type) is { } address) {
                return $"{name} {address}";
            }
        }
        return "No network";
    }

    /// <summary>The IPv4 address, once connected</summary>
    private static IPAddress? Address(NetworkType type) {
        try {
            var controller = NetworkController.FromType(type);
            var address = !controller.IsPresent || !controller.IsConnected ? null
                : controller.NetworkInterface?.GetIPProperties().UnicastAddresses
                      .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
            hadAddress |= address is not null;
            return address;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or NetworkInformationException) {
            return null;     // the adapter went away while looking
        }
    }
}
