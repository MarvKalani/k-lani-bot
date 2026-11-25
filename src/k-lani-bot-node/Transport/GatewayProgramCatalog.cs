using System.Text.Json.Nodes;
using KLaniBot.Cartridges;
using KLaniBot.Inventory;
using KLaniBot.Transport.CompactUi;

namespace KLaniBot.Transport;

// One logical program/build catalog entry can hold a reviewed native bundle and one generated extension without exposing
// their full schemas.
public sealed record GatewayProgramCartridge(CompactProgramIdentity Identity, string Application, string? ProcessName,
    CartridgeOffer? Native, CompactGeneratedCatalogEntry? Generated, string Key, ProgramKind Kind = ProgramKind.Other)
{
    // The operating system family the native bundle was tested on, or empty when only generated functions exist.
    public string Platform => Native?.Platform ?? "";
}

// The host merges exact identities or unambiguous legacy process aliases; duplicate generated files remain uncallable rather
// than silently selected.
public sealed class GatewayProgramCatalog(string root)
{
    private const int MaximumAbilities = 8;
    private const string UseTopicPrefix = "Use/";

    // Throws CompactNodeException or InvalidDataException for unsafe/bounded catalog failure; never loads native recipes during discovery.
    public IReadOnlyList<GatewayProgramCartridge> Read()
    {
        var native = NativeEntries();
        var result = native.ToDictionary(entry => entry.Identity, entry => entry);
        var groups = new CompactGeneratedCatalog(root).Read().GroupBy(entry => entry.Application);
        foreach (var group in groups)
        {
            CompactGeneratedCatalogEntry generated = group.Count() == 1 ? group.First()
                : group.First() with
                {
                    Status = CompactGeneratedCatalogStatus.Ambiguous,
                    FunctionCount = 0
                };
            var matches = NativeMatches(native, generated.Application);
            if (matches.Length == 1)
            {
                var selected = result[matches[0].Identity];
                result[selected.Identity] = selected with
                {
                    Generated = selected.Generated == null ? generated
                    : generated with
                    {
                        Status = CompactGeneratedCatalogStatus.Ambiguous,
                        FunctionCount = 0
                    }
                };
                continue;
            }
            if (matches.Length > 1)
            {
                generated = generated with
                {
                    Status = CompactGeneratedCatalogStatus.Ambiguous,
                    FunctionCount = 0
                };
            }
            var identity = generated.Application;
            result[identity] = new(identity, identity.Key, generated.ProcessName ?? identity.Key, null, generated, CatalogKey(identity));
        }

        return Ordered(Classified(result.Values));
    }

    // Throws InvalidDataException for an invalid target catalogue beside the library.
    private IEnumerable<GatewayProgramCartridge> Classified(IEnumerable<GatewayProgramCartridge> entries)
    {
        var kinds = new GatewayProgramKinds(root);

        return entries.Select(entry => entry with
        {
            Kind = kinds.Of(entry.Application, entry.ProcessName, entry.Platform)
        }).ToArray();
    }

    private static IReadOnlyList<GatewayProgramCartridge> Ordered(IEnumerable<GatewayProgramCartridge> entries)
    {
        return entries.OrderBy(entry => entry.Identity.Key, StringComparer.Ordinal)
            .ThenBy(entry => entry.Identity.Build, StringComparer.Ordinal).ToArray();
    }

    private static GatewayProgramCartridge[] NativeMatches(IReadOnlyList<GatewayProgramCartridge> entries,
        CompactProgramIdentity application)
    {
        var exact = entries.Where(entry => entry.Identity == application).ToArray();

        return exact.Length != 0 ? exact : entries.Where(entry => entry.Identity.Build == application.Build
            && entry.ProcessName == application.Key).ToArray();
    }

    // Throws ArgumentException for absent/ambiguous keys; callers never treat a key as a path.
    public GatewayProgramCartridge Resolve(string key)
    {
        var matches = Read().Where(entry => entry.Key == key).ToArray();
        if (matches.Length != 1)
        {
            throw new ArgumentException("Select one exact current program/build catalog key.");
        }

        return matches[0];
    }

    // Throws CompactNodeException when one observed variant/build maps to conflicting or uncallable generated documents.
    public CompactGeneratedCatalogEntry? Generated(CompactProgramIdentity observed)
    {
        var entries = Read();
        var exact = entries.Where(entry => entry.Identity == observed || entry.Generated?.Application == observed).ToArray();
        var matches = exact.Length != 0 ? exact : entries.Where(entry => entry.ProcessName == observed.Key
            && entry.Identity.Build == observed.Build).ToArray();
        if (matches.Length == 0)
        {
            return null;
        }
        if (matches.Length != 1 || matches[0].Generated is { Status: not CompactGeneratedCatalogStatus.Available })
        {
            throw new CompactNodeException("Generated program identity is ambiguous, invalid or has an unsupported version.");
        }

        return matches[0].Generated;
    }

    // Throws InvalidDataException for native catalog bounds and IO/JSON errors in a selected valid manifest's metadata.
    private IReadOnlyList<GatewayProgramCartridge> NativeEntries()
    {
        var offers = CartridgeCatalogue.Load(root).Where(offer => Path.GetFileName(offer.Path) == "cartridge.json")
            .GroupBy(offer => new CompactProgramIdentity(offer.CartridgeId, offer.ApplicationVersion?.Raw ?? ""));
        var entries = new List<GatewayProgramCartridge>();
        foreach (var group in offers)
        {
            var selected = group.OrderByDescending(offer => Revision(offer.CartridgeVersion))
                .ThenBy(offer => offer.Path, StringComparer.Ordinal).First();
            JsonNode? document = JsonNode.Parse(File.ReadAllBytes(selected.Path));
            string? process = document?["target"]?["process_name"]?.ToString();
            entries.Add(new(group.Key, selected.Application, process, WithRecipeNames(selected), null, CatalogKey(group.Key)));
        }

        return entries;
    }

    // A function is called by the name its recipe is registered under, which may differ from its manifest entry name.
    // A bundle whose recipes cannot be read keeps the manifest names; it then lists no function in ui_info.
    private static CartridgeOffer WithRecipeNames(CartridgeOffer offer)
    {
        if (!GatewayBundleFunctions.TryRead(offer.Path, out var functions))
        {
            return offer;
        }

        return offer with
        {
            EntryPoints = functions.Select(function => function.Name).ToArray()
        };
    }

    private static Version Revision(string value)
    {
        return Version.TryParse(value, out var revision) ? revision : new(0, 0);
    }

    // A readable key, program@build. Percent escapes keep it unambiguous when a program or build contains @ or %.
    public static string CatalogKey(CompactProgramIdentity identity)
    {
        return EscapeKeyPart(identity.Key) + "@" + EscapeKeyPart(identity.Build);
    }

    private static string EscapeKeyPart(string part)
    {
        return part.Replace("%", "%25", StringComparison.Ordinal).Replace("@", "%40", StringComparison.Ordinal);
    }

    // Only what a model needs to pick a program: absent values are left out instead of sent as null.
    public static JsonObject Describe(GatewayProgramCartridge entry)
    {
        var description = new JsonObject
        {
            ["key"] = entry.Key,
            ["application"] = entry.Application,
            ["build"] = entry.Identity.Build
        };
        if (entry.Native != null)
        {
            description["platform"] = entry.Native.Platform + "-" + entry.Native.Architecture;
        }
        description["function_count"] = (entry.Native?.EntryPoints.Length ?? 0) + (entry.Generated?.FunctionCount ?? 0);
        description["can"] = new JsonArray(Abilities(entry).Select(ability => (JsonNode?)JsonValue.Create(ability)).ToArray());
        if (entry.Native != null)
        {
            description["validation"] = entry.Native.Validation.ToString();
        }
        if (entry.Generated is { Status: not CompactGeneratedCatalogStatus.Available } generated)
        {
            description["generated_status"] = generated.Status.ToString();
        }

        return description;
    }

    // The task branches below Use, two levels deep (Mail/Sort, Window); the function names when no function names a Use branch.
    public static string[] Abilities(GatewayProgramCartridge entry)
    {
        string[] topics = (entry.Native?.Topics ?? []).Concat(entry.Generated?.Topics ?? []).ToArray();
        string[] uses = topics.Where(topic => topic.StartsWith(UseTopicPrefix, StringComparison.Ordinal))
            .Select(topic => string.Join("/", topic[UseTopicPrefix.Length..].Split('/').Take(2)))
            .Distinct(StringComparer.Ordinal).ToArray();
        string[] abilities = uses.Length != 0 ? uses : entry.Native?.EntryPoints ?? [];

        return abilities.Take(MaximumAbilities).ToArray();
    }
}
