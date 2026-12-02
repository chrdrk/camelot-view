using System.Resources;
using System.Runtime.CompilerServices;

namespace CamelotView.Localization;

/// <summary>
/// Texts of the Device page: header, cards, column headers, the rows built from what the
/// recorder declares and the states of each card.
/// </summary>
public static class DeviceText
{
    private static readonly ResourceManager Resources = new(typeof(DeviceText));

    // Page header
    public static string PageTitle => Get();
    public static string PageDescription => Get();
    public static string RefreshButton => Get();
    public static string RefreshTooltip => Get();

    // Card titles
    public static string SectionDevice => Get();
    public static string SectionNetwork => Get();
    public static string SectionDisks => Get();
    public static string SectionChannels => Get();
    public static string SectionPlans => Get();
    public static string SectionMotion => Get();
    public static string SectionUsers => Get();
    public static string SectionSessions => Get();

    // Column headers
    public static string ColumnChannel => Get();
    public static string ColumnName => Get();
    public static string ColumnCameraIp => Get();
    public static string ColumnPort => Get();
    public static string ColumnProtocol => Get();
    public static string ColumnMode => Get();
    public static string ColumnSchedule => Get();
    public static string ColumnPrePost => Get();
    public static string ColumnState => Get();
    public static string ColumnSensitivity => Get();
    public static string ColumnArea => Get();
    public static string ColumnUser => Get();
    public static string ColumnRole => Get();
    public static string ColumnOrigin => Get();
    public static string ColumnSessions => Get();
    public static string ColumnUsers => Get();
    public static string ColumnLastLogin => Get();

    // Notes under the tables
    public static string UsersPasswordsNote => Get();
    public static string SessionsNote => Get();

    // Status of the page and of the cards
    public static string StatusNotConfigured => Get();
    public static string GlobalNotConfigured => Get();
    public static string StatusLoading => Get();
    /// <summary>{0} = recorder address.</summary>
    public static string GlobalReading => Get();
    /// <summary>{0} = error message.</summary>
    public static string GlobalError => Get();
    /// <summary>{0} = time of the update, {1} = seconds the reading took.</summary>
    public static string GlobalUpdated => Get();
    public static string StatusNotAvailable => Get();
    public static string UsersNotAvailable => Get();
    /// <summary>{0} = number of accounts.</summary>
    public static string UsersCount => Get();
    public static string DisksNotReported => Get();
    /// <summary>{0} = position of the bay in the list.</summary>
    public static string DiskTitle => Get();
    public static string ChannelsNotAvailable => Get();
    /// <summary>{0} = <see cref="CameraCountOne"/>/<see cref="CameraCountMany"/> for the channels with a camera, {1} = <see cref="ChannelCountOne"/>/<see cref="ChannelCountMany"/>.</summary>
    public static string CamerasOnChannels => Get();
    /// <summary>{0} = number of cameras (1).</summary>
    public static string CameraCountOne => Get();
    /// <summary>{0} = number of cameras (not 1).</summary>
    public static string CameraCountMany => Get();
    /// <summary>{0} = number of channels (1).</summary>
    public static string ChannelCountOne => Get();
    /// <summary>{0} = number of channels (not 1).</summary>
    public static string ChannelCountMany => Get();
    public static string NoChannelWithCamera => Get();
    /// <summary>{0} = channel being read, {1} = channels to read.</summary>
    public static string ChannelProgress => Get();
    public static string NotRead => Get();
    public static string NoSessionsReported => Get();
    /// <summary>{0} = <see cref="SessionCountOne"/>/<see cref="SessionCountMany"/>, {1} = <see cref="OriginCountOne"/>/<see cref="OriginCountMany"/>.</summary>
    public static string SessionsFromOrigins => Get();
    /// <summary>{0} = number of sessions (1).</summary>
    public static string SessionCountOne => Get();
    /// <summary>{0} = number of sessions (not 1).</summary>
    public static string SessionCountMany => Get();
    /// <summary>{0} = number of origins (1).</summary>
    public static string OriginCountOne => Get();
    /// <summary>{0} = number of origins (not 1).</summary>
    public static string OriginCountMany => Get();

    // Device card
    public static string RowAddress => Get();
    public static string RowDeviceName => Get();
    public static string RowType => Get();
    public static string RowSerialNumber => Get();
    public static string RowFirmwareVersion => Get();
    public static string RowCompatibility => Get();
    public static string RowHardwareVersion => Get();
    public static string RowChannels => Get();
    public static string RowPorts => Get();
    public static string RowAlarmInputsOutputs => Get();
    /// <summary>{0} = number of alarm inputs (1).</summary>
    public static string AlarmInputOne => Get();
    /// <summary>{0} = number of alarm inputs (not 1).</summary>
    public static string AlarmInputMany => Get();
    /// <summary>{0} = number of alarm outputs (1).</summary>
    public static string AlarmOutputOne => Get();
    /// <summary>{0} = number of alarm outputs (not 1).</summary>
    public static string AlarmOutputMany => Get();
    public static string RowLocalVideoOutput => Get();
    public static string RowSmartAnalysis => Get();
    public static string SmartSupported => Get();
    public static string SmartNotSupported => Get();
    public static string RowDeclaredIps => Get();

    // Network and time card
    public static string NetworkDataNotAvailable => Get();
    public static string NetworkSettingsNotRead => Get();
    public static string DateTimeNotRead => Get();
    /// <summary>{0} = minutes the device clock is ahead (+) or behind (-).</summary>
    public static string DriftMinutes => Get();
    /// <summary>{0} = hours the device clock is ahead (+) or behind (-).</summary>
    public static string DriftHours => Get();
    public static string RowInterface => Get();
    public static string RowIpAddress => Get();
    public static string IpStatic => Get();
    public static string DnsAutomatic => Get();
    public static string DnsManual => Get();
    public static string DnsNone => Get();
    public static string RowDevicePorts => Get();
    public static string Enabled => Get();
    public static string Disabled => Get();
    /// <summary>{0} = DDNS service.</summary>
    public static string DdnsEnabled => Get();
    /// <summary>{0} = DDNS domain.</summary>
    public static string DdnsDomain => Get();
    /// <summary>{0} = DDNS user name.</summary>
    public static string DdnsUser => Get();
    /// <summary>{0} = DDNS service.</summary>
    public static string DdnsDisabled => Get();
    public static string RowEmail => Get();
    /// <summary>{0} = SMTP server, {1} = SMTP port.</summary>
    public static string EmailConfigured => Get();
    /// <summary>{0} = sender address.</summary>
    public static string EmailSender => Get();
    /// <summary>{0} = recipient addresses.</summary>
    public static string EmailRecipients => Get();
    public static string EmailNotConfigured => Get();
    public static string RowDeviceTime => Get();
    public static string ValueNotAvailable => Get();
    public static string RowTimeZone => Get();
    /// <summary>{0} = code of the type, as the firmware gives it.</summary>
    public static string TypeNumber => Get();
    /// <summary>{0} = offset in minutes.</summary>
    public static string TimeZoneOffset => Get();
    /// <summary>{0} = NTP server.</summary>
    public static string NtpEnabled => Get();
    public static string NtpServerNotSet => Get();
    /// <summary>{0} = hours between two synchronizations.</summary>
    public static string NtpInterval => Get();
    public static string RowDaylightSaving => Get();
    /// <summary>{0} = minutes added.</summary>
    public static string DaylightSavingEnabled => Get();
    public static string DaylightSavingDisabled => Get();

    // Disks card
    public static string DiskSlotEmpty => Get();
    /// <summary>{0} = used space, {1} = capacity, {2} = free space.</summary>
    public static string DiskUsage => Get();
    /// <summary>{0} = used fraction.</summary>
    public static string DiskUsedPercent => Get();
    public static string DiskAbsent => Get();
    public static string DiskRecording => Get();
    public static string DiskNotInitialized => Get();
    public static string DiskNormal => Get();
    /// <summary>{0} = status code, as the firmware gives it.</summary>
    public static string DiskStatusCode => Get();
    /// <summary>{0} = <see cref="BayCountOne"/>/<see cref="BayCountMany"/>.</summary>
    public static string DisksNonePresent => Get();
    /// <summary>{0} = <see cref="DiskCountOne"/>/<see cref="DiskCountMany"/> for the disks present, {1} = <see cref="BayCountOne"/>/<see cref="BayCountMany"/>, {2} = free space, {3} = total capacity.</summary>
    public static string DisksSummary => Get();
    /// <summary>{0} = number of disks (1).</summary>
    public static string DiskCountOne => Get();
    /// <summary>{0} = number of disks (not 1).</summary>
    public static string DiskCountMany => Get();
    /// <summary>{0} = number of bays (1).</summary>
    public static string BayCountOne => Get();
    /// <summary>{0} = number of bays (not 1).</summary>
    public static string BayCountMany => Get();

    // Channels, schedules, motion (when every channel is read: ChannelCountOne/ChannelCountMany)
    /// <summary>{0} = <see cref="ChannelsReadOne"/>/<see cref="ChannelsReadMany"/>, {1} = <see cref="ChannelsNotAvailableOne"/>/<see cref="ChannelsNotAvailableMany"/>.</summary>
    public static string ChannelsPartial => Get();
    /// <summary>{0} = channels read (1).</summary>
    public static string ChannelsReadOne => Get();
    /// <summary>{0} = channels read (not 1).</summary>
    public static string ChannelsReadMany => Get();
    /// <summary>{0} = channels not read (1).</summary>
    public static string ChannelsNotAvailableOne => Get();
    /// <summary>{0} = channels not read (not 1).</summary>
    public static string ChannelsNotAvailableMany => Get();
    public static string DayMonday => Get();
    public static string DayTuesday => Get();
    public static string DayWednesday => Get();
    public static string DayThursday => Get();
    public static string DayFriday => Get();
    public static string DaySaturday => Get();
    public static string DaySunday => Get();
    /// <summary>{0} = number of a day beyond the seventh.</summary>
    public static string DayNumber => Get();
    public static string NoTimeSlot => Get();
    public static string MotionGridNotAvailable => Get();
    /// <summary>{0} = rows, {1} = columns.</summary>
    public static string MotionWholeImage => Get();
    /// <summary>{0} = monitored cells (1), {1} = cells, {2} = rows, {3} = columns, {4} = monitored fraction.</summary>
    public static string MotionCellsOne => Get();
    /// <summary>{0} = monitored cells (not 1), {1} = cells, {2} = rows, {3} = columns, {4} = monitored fraction.</summary>
    public static string MotionCellsMany => Get();

    // Recording modes
    public static string RecordModeNone => Get();
    public static string RecordModeScheduled => Get();
    public static string RecordModeAlarm => Get();
    public static string RecordModeScheduledAndAlarm => Get();
    /// <summary>{0} = mode code, as the firmware gives it.</summary>
    public static string RecordModeNumber => Get();

    // User roles
    public static string RoleAdministrator => Get();
    public static string RoleDefault => Get();
    public static string RoleOperator => Get();
    public static string RoleNormalUser => Get();
    public static string RoleNone => Get();
    /// <summary>{0} = level code, as the firmware gives it.</summary>
    public static string RoleLevel => Get();

    // Sessions card
    public static string SessionOriginLocal => Get();

    private static string Get([CallerMemberName] string key = "") => TextLookup.Get(Resources, key);
}
