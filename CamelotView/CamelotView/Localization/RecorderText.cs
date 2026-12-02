using System.Resources;
using System.Runtime.CompilerServices;

namespace CamelotView.Localization;

/// <summary>
/// Texts produced by the recorder services and shown by the pages that use them: reasons of a
/// failed login, connection test, firmware verdict, network search, RTSP read errors.
/// </summary>
public static class RecorderText
{
    private static readonly ResourceManager Resources = new(typeof(RecorderText));

    // Why the login failed
    /// <summary>{0} = address and port of the recorder.</summary>
    public static string LoginUnreachable => Get();
    public static string LoginNotSupported => Get();
    public static string LoginWrongCredentials => Get();
    public static string LoginFailed => Get();

    // Connection test
    public static string ClientNotInitialized => Get();
    /// <summary>{0} = device type and serial number, {1} = firmware verdict.</summary>
    public static string Connected => Get();
    public static string GenericDevice => Get();

    // Device type declared at login
    public static string DeviceTypeIpCamera => Get();
    /// <summary>{0} = DVRType code, as the firmware gives it.</summary>
    public static string DeviceTypeNumber => Get();

    // Firmware verdict
    public static string FirmwareUndeclared => Get();
    /// <summary>{0} = firmware version.</summary>
    public static string FirmwareTested => Get();
    /// <summary>{0} = firmware version, {1} = tested version.</summary>
    public static string FirmwareSameInterface => Get();
    /// <summary>{0} = firmware version.</summary>
    public static string FirmwareUntested => Get();

    // Network search
    public static string DiscoverySubnetUnknown => Get();
    /// <summary>{0} = first three parts of the subnet.</summary>
    public static string DiscoveryScanning => Get();
    public static string DiscoveryCompleted => Get();
    /// <summary>{0} = address of the device.</summary>
    public static string DiscoveredDeviceName => Get();

    // RTSP sessions opened by hand
    public static string RtspStreamNotRecognized => Get();
    public static string RtspConnectionClosed => Get();

    private static string Get([CallerMemberName] string key = "") => TextLookup.Get(Resources, key);
}
