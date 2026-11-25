using KLaniBot.Inventory;

namespace KLaniBot.Transport;

// Use case: the catalog groups its programs by kind. A cartridge does not name its kind; a target catalogue does, and a
// cartridge is matched to one of its targets with the scanner's strict name rules. The operator's targets.json beside the
// library wins over the one built into the program. Grouping must never stop selection or reuse, so an unreadable
// operator file falls back to the built-in catalogue.
internal sealed class GatewayProgramKinds
{
    private const string TargetFileName = "targets.json";
    private static readonly string[] OperatingSystemFamilies = ["windows", "linux", "macos"];
    private readonly IReadOnlyList<ApplicationTarget> _targets;

    // Throws InvalidDataException only when the built-in catalogue is invalid, which a tested build never ships.
    public GatewayProgramKinds(string root)
    {
        string file = Path.Combine(root, TargetFileName);
        if (File.Exists(file) && TryLoad(file, out IReadOnlyList<ApplicationTarget> own))
        {
            _targets = own;
            return;
        }
        _targets = ApplicationTargetCatalogue.BuiltIn();
    }

    private static bool TryLoad(string file, out IReadOnlyList<ApplicationTarget> targets)
    {
        try
        {
            targets = ApplicationTargetCatalogue.Load(file);
            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            targets = [];
            return false;
        }
    }

    // A program without a matching target, or a target without a kind, is Other.
    public ProgramKind Of(string application, string? processName, string platform)
    {
        string[] identifiers = processName == null ? [] : [processName, processName + ".exe"];
        var evidence = new ApplicationEvidence(application, "", "", "cartridge", identifiers);
        string[] families = OperatingSystemFamilies.Contains(platform) ? [platform] : OperatingSystemFamilies;

        foreach (ApplicationTarget target in _targets)
        {
            if (families.Any(family => TargetMatcher.TryMatch(target, family, evidence, out _)))
            {
                return target.Kind;
            }
        }
        return ProgramKind.Other;
    }
}
