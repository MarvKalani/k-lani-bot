using System.Text.Json.Nodes;
using KLaniBot.Cartridges;
using KLaniBot.Inventory;

namespace KLaniBot.Transport;

// A controller exposes a paged local library. Discovery reads metadata only; selecting a known key loads its pinned
// recipes. A newly installed bundle is discovered on the next catalog request without changing MCP tool definitions.
public sealed class GatewayCartridgeLibrary
{
    public const string CatalogPath = "Catalog";
    public const string SelectFunction = "cartridge_select";
    public const string UnloadFunction = "cartridge_unload";
    private const int PageSize = 20;
    private const string PathRule = "Use Catalog, Catalog/<kind> or Catalog/<kind>/<nonnegative offset>.";
    private readonly string _directory;
    public string DirectoryPath => _directory;
    public string? DefaultManifest
    {
        get;
    }

    // Throws DirectoryNotFoundException when the configured file or directory does not exist.
    public GatewayCartridgeLibrary(string path)
    {
        string full = Path.GetFullPath(path);
        CartridgeManifest.RejectLinks(full);
        if (File.Exists(full))
        {
            DefaultManifest = full;
            _directory = Path.GetDirectoryName(full)!;
        }
        else if (Directory.Exists(full))
        {
            _directory = full;
        }
        else
        {
            throw new DirectoryNotFoundException("The configured cartridge library does not exist.");
        }
    }

    // Catalog lists the program kinds; while the whole library fits one page it also lists their programs, so a small
    // library needs one call. Catalog/<kind>[/<offset>] pages through one kind. A known node platform ("windows-uia")
    // hides bundles tested on another operating system and says how many.
    // Throws ArgumentException for an invalid catalog path and InvalidDataException for an oversized library.
    public JsonObject Browse(string path, string? nodePlatform = null)
    {
        CatalogPage page = ParsePath(path);

        GatewayProgramCartridge[] all = new GatewayProgramCatalog(_directory).Read().ToArray();
        string family = OperatingSystemFamily(nodePlatform);
        GatewayProgramCartridge[] offers = all.Where(offer => Fits(offer, family)).ToArray();
        JsonObject reply = page.Kind == null ? KindIndex(offers) : KindPage(offers, page.Kind.Value, page.Offset);
        if (offers.Length != all.Length)
        {
            reply["platform"] = family;
            reply["hidden_other_platform"] = all.Length - offers.Length;
        }

        return reply;
    }

    // One catalog request: no kind for the index, or one kind with the offset of its first entry.
    private sealed record CatalogPage(ProgramKind? Kind, int Offset);

    // Throws ArgumentException for a path that is not Catalog, Catalog/<kind> or Catalog/<kind>/<nonnegative offset>.
    private static CatalogPage ParsePath(string path)
    {
        string[] parts = path.Split('/');
        if (parts[0] != CatalogPath || parts.Length > 3)
        {
            throw new ArgumentException(PathRule);
        }
        if (parts.Length == 1)
        {
            return new CatalogPage(null, 0);
        }
        int offset = 0;
        if (!ProgramKindNames.TryParse(parts[1], out ProgramKind kind)
            || (parts.Length == 3 && (!int.TryParse(parts[2], out offset) || offset < 0)))
        {
            throw new ArgumentException(PathRule);
        }

        return new CatalogPage(kind, offset);
    }

    private static string OperatingSystemFamily(string? nodePlatform)
    {
        return string.IsNullOrEmpty(nodePlatform) || nodePlatform == "unknown" ? "" : nodePlatform.Split('-')[0];
    }

    // Generated functions carry no tested platform and stay listed; so does everything while the node platform is unknown.
    private static bool Fits(GatewayProgramCartridge offer, string family)
    {
        return family.Length == 0 || offer.Platform.Length == 0 || offer.Platform == family;
    }

    private static JsonObject KindIndex(GatewayProgramCartridge[] offers)
    {
        bool listPrograms = offers.Length <= PageSize;
        var kinds = new JsonArray();
        foreach (var group in offers.GroupBy(offer => offer.Kind).OrderBy(group => ProgramKindNames.Of(group.Key), StringComparer.Ordinal))
        {
            var kind = new JsonObject { ["kind"] = ProgramKindNames.Of(group.Key) };
            if (listPrograms)
            {
                kind["cartridges"] = new JsonArray(group.Select(offer => (JsonNode?)GatewayProgramCatalog.Describe(offer)).ToArray());
            }
            else
            {
                kind["count"] = group.Count();
                kind["path"] = CatalogPath + "/" + ProgramKindNames.Of(group.Key);
            }
            kinds.Add(kind);
        }

        return new JsonObject
        {
            ["success"] = true,
            ["total"] = offers.Length,
            ["kinds"] = kinds,
            ["select_function"] = SelectFunction
        };
    }

    private static JsonObject KindPage(GatewayProgramCartridge[] offers, ProgramKind kind, int offset)
    {
        GatewayProgramCartridge[] ofKind = offers.Where(offer => offer.Kind == kind).ToArray();
        var entries = ofKind.Skip(offset).Take(PageSize).Select(offer => (JsonNode?)GatewayProgramCatalog.Describe(offer));
        string kindPath = CatalogPath + "/" + ProgramKindNames.Of(kind);

        var page = new JsonObject
        {
            ["success"] = true,
            ["kind"] = ProgramKindNames.Of(kind),
            ["total"] = ofKind.Length,
            ["cartridges"] = new JsonArray(entries.ToArray()),
            ["select_function"] = SelectFunction
        };
        if (offset + PageSize < ofKind.Length)
        {
            page["next_path"] = kindPath + "/" + (offset + PageSize);
        }
        return page;
    }

    // Throws ArgumentException when the selected key is absent or ambiguous in the configured library.
    public string Resolve(string key)
    {
        var selected = new GatewayProgramCatalog(_directory).Resolve(key);
        if (selected.Native == null)
        {
            throw new ArgumentException("Selected program has no native bundle; use its generated extension route.");
        }

        return selected.Native.Path;
    }

}
