using System.Text.Json.Nodes;

namespace KLaniBot.Transport.CompactUi;

// When the compact gateway lists the screen tools (ui_observe, ui_act, ui_apply, ui_input): right at the start, or only
// once a task needs exploration because no stored function fits.
public enum CompactUiToolExposure
{
    OnDemand,
    All
}

// Use case: routine work runs stored functions and never needs the screen tools, whose descriptions are most of the
// compact tool list. On demand, tools/list starts without them; the routed function load_ui_tools adds them and the
// gateway tells the client that its tool list changed. Calls by name work in either state.
public sealed class CompactScreenTools(CompactUiToolExposure exposure)
{
    public const string LoadFunction = "load_ui_tools";
    public const string Option = "--ui-tools";
    // ui_info repeats the hint in this field for clients that omit server instructions.
    public const string InfoField = "screen_tools";
    public const string LoadHint = "When no listed function fits the task, call cartridge_call {function: \"" + LoadFunction
        + "\"} to list the screen tools for exploring.";
    private static readonly CompactUiTool[] ScreenTools =
        [CompactUiTool.Observe, CompactUiTool.Act, CompactUiTool.Apply, CompactUiTool.Input];
    private bool _listed = exposure == CompactUiToolExposure.All;
    private bool _changed;

    public bool Listed => _listed;

    public JsonArray Descriptors()
    {
        var all = CompactGatewayTools.Descriptors();
        if (_listed)
        {
            return all;
        }

        var routing = all.OfType<JsonObject>().Where(descriptor => !IsScreenTool(descriptor["name"]!.ToString()));
        return new JsonArray(routing.Select(descriptor => (JsonNode?)descriptor.DeepClone()).ToArray());
    }

    public JsonObject Load()
    {
        _changed = !_listed;
        _listed = true;

        return new JsonObject
        {
            ["success"] = true,
            ["listed"] = new JsonArray("ui_observe", "ui_act", "ui_apply", "ui_input"),
            ["next"] = "Explore with ui_observe and ui_act; Programming.learn turns a verified ui_act demonstration into a stored "
                + "function. If these tools do not appear, this client ignores tool list changes: start the gateway with "
                + Option + " all."
        };
    }

    // True once after the list grew, so that the gateway sends exactly one notifications/tools/list_changed.
    public bool TakeListChange()
    {
        bool changed = _changed;
        _changed = false;

        return changed;
    }

    private static bool IsScreenTool(string name)
    {
        return CompactGatewayTools.TryTool(name, out CompactUiTool tool) && ScreenTools.Contains(tool);
    }

    // Throws ArgumentException for a value other than on-demand or all.
    public static CompactUiToolExposure Parse(string? value)
    {
        return value switch
        {
            null or "on-demand" => CompactUiToolExposure.OnDemand,
            "all" => CompactUiToolExposure.All,
            _ => throw new ArgumentException("Use " + Option + " on-demand or " + Option + " all.")
        };
    }
}
