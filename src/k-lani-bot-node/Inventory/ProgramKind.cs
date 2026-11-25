namespace KLaniBot.Inventory;

// What a person uses a program for. The cartridge catalog groups its entries by kind, so that a model first reads
// a few group names and then only the group its task belongs to.
public enum ProgramKind
{
    TextEditor,
    Office,
    Mail,
    AiAssistant,
    ThreeDPrinting,
    ThreeDGraphics,
    Other
}

// Use case: the target catalogue file names each program's kind, and a catalog path Catalog/<kind> selects one group;
// both spell a kind with these names.
public static class ProgramKindNames
{
    private static readonly ProgramKind[] AllKinds = Enum.GetValues<ProgramKind>();

    public static string Of(ProgramKind kind)
    {
        return kind switch
        {
            ProgramKind.TextEditor => "text_editor",
            ProgramKind.Office => "office",
            ProgramKind.Mail => "mail",
            ProgramKind.AiAssistant => "ai_assistant",
            ProgramKind.ThreeDPrinting => "3d_printing",
            ProgramKind.ThreeDGraphics => "3d_graphics",
            ProgramKind.Other => "other",
            _ => throw new System.Diagnostics.UnreachableException()
        };
    }

    public static bool TryParse(string? name, out ProgramKind kind)
    {
        kind = ProgramKind.Other;
        foreach (ProgramKind candidate in AllKinds)
        {
            if (Of(candidate) == name)
            {
                kind = candidate;
                return true;
            }
        }

        return false;
    }
}
