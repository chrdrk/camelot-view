using System.Resources;
using System.Runtime.CompilerServices;

namespace CamelotView.Localization;

/// <summary>
/// Texts of the first-run wizard and of the video connection check it runs
/// (<c>VideoConnectionCheck</c>).
/// </summary>
public static class SetupText
{
    private static readonly ResourceManager Resources = new(typeof(SetupText));

    // Window
    public static string WizardTitle => Get();
    public static string WizardHeading => Get();
    public static string WizardIntro => Get();

    // Recorder fields
    public static string IpAddressLabel => Get();
    public static string RtspPortLabel => Get();
    public static string UsernameLabel => Get();
    public static string HttpPortLabel => Get();
    public static string PasswordLabel => Get();
    public static string CamerasLabel => Get();
    public static string CamerasToolTip => Get();
    public static string BrandModelLabel => Get();
    public static string AddressMissingMessage => Get();
    public static string AddressMissingCaption => Get();

    // Network search
    public static string ScanButton => Get();

    // Connection test
    public static string TestButton => Get();
    public static string TestHelp => Get();
    public static string TestNoAddress => Get();
    public static string TestInProgress => Get();
    /// <summary>{0} = what went wrong.</summary>
    public static string TestError => Get();
    /// <summary>{0} = the recorder's answer, {1} = channels (1), {2} = <see cref="OutOfChannels"/> or nothing.</summary>
    public static string ChannelsToConfigureOne => Get();
    /// <summary>{0} = the recorder's answer, {1} = channels (not 1), {2} = <see cref="OutOfChannels"/> or nothing.</summary>
    public static string ChannelsToConfigureMany => Get();
    /// <summary>{0} = all the recorder's channels.</summary>
    public static string OutOfChannels => Get();

    // Buttons
    public static string SkipButton => Get();
    public static string StartButton => Get();

    // Video check (one channel, main and sub stream)
    /// <summary>{0} = channel, {1} = the reason (<c>Reason…</c>).</summary>
    public static string VideoNoAnswer => Get();
    /// <summary>{0} = channel, {1} = codec in parentheses or nothing, {2} = <see cref="SubStreamToo"/> or <see cref="SubStreamNot"/>, {3} = <c>MotionEvents…</c>, {4} = <c>Audio…</c>.</summary>
    public static string VideoAnswers => Get();
    public static string SubStreamToo => Get();
    /// <summary>{0} = the reason (<c>Reason…</c>).</summary>
    public static string SubStreamNot => Get();
    public static string MotionEventsPresent => Get();
    public static string MotionEventsMissing => Get();
    public static string AudioPresent => Get();
    public static string AudioMissing => Get();
    public static string ReasonUnreachable => Get();
    public static string ReasonWrongCredentials => Get();
    public static string ReasonWrongAddress => Get();
    public static string ReasonOtherAuthentication => Get();
    public static string ReasonUnrecognized => Get();
    public static string DetailNotRtsp => Get();
    public static string DetailNoVideoTrack => Get();
    /// <summary>{0} = the first line of the device's answer.</summary>
    public static string DetailResponse => Get();
    public static string DetailInvalidAddress => Get();

    private static string Get([CallerMemberName] string key = "") => TextLookup.Get(Resources, key);
}
