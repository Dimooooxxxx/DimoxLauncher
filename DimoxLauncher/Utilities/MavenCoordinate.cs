namespace DimoxLauncher.Utilities;

/// <summary>Maven coordinate used by Minecraft libraries (group:artifact:version[:classifier][@ext]).</summary>
public sealed class MavenCoordinate
{
    private MavenCoordinate(string group, string artifact, string version, string? classifier, string extension)
    {
        Group = group;
        Artifact = artifact;
        Version = version;
        Classifier = classifier;
        Extension = extension;
    }

    public string Group { get; }
    public string Artifact { get; }
    public string Version { get; }
    public string? Classifier { get; }
    public string Extension { get; }

    public string GroupArtifact => $"{Group}:{Artifact}";
    public string ClassifierKey => $"{Group}:{Artifact}:{Classifier ?? string.Empty}";
    public string FileName => $"{Artifact}-{Version}{(string.IsNullOrEmpty(Classifier) ? string.Empty : "-" + Classifier)}.{Extension}";
    public string RelativePath => $"{Group.Replace('.', '/')}/{Artifact}/{Version}/{FileName}";

    public MavenCoordinate WithClassifier(string? classifier, string? extension = null)
        => new(Group, Artifact, Version, classifier, extension ?? Extension);

    public static bool TryParse(string? name, out MavenCoordinate coordinate)
    {
        coordinate = null!;
        if (string.IsNullOrWhiteSpace(name)) return false;

        var raw = name.Trim();
        var extension = "jar";
        var at = raw.LastIndexOf('@');
        if (at > 0)
        {
            extension = raw[(at + 1)..];
            raw = raw[..at];
        }

        var parts = raw.Split(':');
        if (parts.Length is < 3 or > 4) return false;
        if (parts.Any(string.IsNullOrWhiteSpace)) return false;

        coordinate = new MavenCoordinate(parts[0], parts[1], parts[2], parts.Length == 4 ? parts[3] : null, extension);
        return true;
    }

    public static MavenCoordinate Parse(string name)
        => TryParse(name, out var coordinate) ? coordinate : throw new FormatException($"Invalid Maven coordinate '{name}'.");

    public override string ToString() => $"{Group}:{Artifact}:{Version}" + (Classifier is null ? string.Empty : ":" + Classifier);
}
