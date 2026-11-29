using DimoxLauncher.Localization;
using DimoxLauncher.Models.Minecraft;

namespace DimoxLauncher.Models;

/// <summary>A Java runtime discovered on the machine.</summary>
public sealed class JavaRuntime
{
    public string ExecutablePath { get; init; } = string.Empty;
    public string Home { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public int MajorVersion { get; init; }
    public string Vendor { get; init; } = "Unknown";
    public string Architecture { get; init; } = string.Empty;
    public bool Is64Bit { get; init; }

    public string DisplayName => $"{ShortName} — {VendorLabel}";
    public string ShortName => MajorVersion > 0 ? $"Java {MajorVersion}" : "Java";
    public string VersionLabel => string.IsNullOrWhiteSpace(Version) ? ShortName : $"Java {Version}";
    public string VendorLabel => Vendor == "Unknown" ? Loc.T("Java.UnknownVendor") : Vendor;
    public string FullLabel => $"{ShortName} ({Version}) · {VendorLabel} · {(Is64Bit ? Loc.T("Java.Bit64") : Loc.T("Java.Bit32"))}";
    public string HomeLabel => string.IsNullOrWhiteSpace(Home) ? ExecutablePath : Home;

    public override string ToString() => $"{DisplayName} ({ExecutablePath})";
}

public sealed record JavaCompatibility(bool IsCompatible, string? Error, string? Warning)
{
    public static JavaCompatibility Ok(string? warning = null) => new(true, null, warning);
    public static JavaCompatibility Fail(string error, string? warning = null) => new(false, error, warning);
}

public sealed record JavaRequirement(int MajorVersion, string Reason)
{
    public string ShortLabel => Loc.F("Java.Requirement", MajorVersion);
}

public static class JavaGuidance
{
    public const string AdoptiumUrl = "https://adoptium.net/temurin/releases/";
    public const string MicrosoftJavaUrl = "https://learn.microsoft.com/java/openjdk/download";
    public const string AzulUrl = "https://www.azul.com/downloads/";

    public static string ForMajor(int major) => major switch
    {
        <= 8 => Loc.T("Java.Guidance.8"),
        <= 16 => Loc.T("Java.Guidance.16"),
        <= 17 => Loc.T("Java.Guidance.17"),
        <= 21 => Loc.T("Java.Guidance.21"),
        _ => Loc.F("Java.Guidance.Other", major)
    };
}
