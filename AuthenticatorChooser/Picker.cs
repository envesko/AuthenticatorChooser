namespace AuthenticatorChooser;

internal enum PickerKind { LegacySignIn, SignIn, SaveLocation }
internal enum Choice { Other, Phone, Key }
internal enum LabelRole { Text, Group, Image, Other }

// Exact, case-sensitive matches. The two sign-in titles coincide in some languages.
internal sealed record PickerLabels(
    IEnumerable<string> LegacyTitles, IEnumerable<string> Titles,
    IEnumerable<string> LegacySaveTitles, IEnumerable<string> SaveTitles,
    IEnumerable<string> Keys, IEnumerable<string> Phones) {

    public PickerKind? Identify(string? icon, string? title, bool allowSave) {
        if (string.IsNullOrWhiteSpace(title)) return null;
        bool legacy = icon == "WindowLogo";
        if (!legacy && icon != "WindowSecurityLogo") return null;

        bool signIn = (legacy ? LegacyTitles : Titles).Contains(title, StringComparer.Ordinal);
        bool save = (legacy ? LegacySaveTitles : SaveTitles).Contains(title, StringComparer.Ordinal);
        if (signIn == save) return null;
        if (save) return allowSave ? PickerKind.SaveLocation : null;
        return legacy ? PickerKind.LegacySignIn : PickerKind.SignIn;
    }

    public Choice ClassifyRow<T>(T row, Func<T, T[]> children, Func<T, (string ClassName, LabelRole Role)> describe, Func<T, string> name) {
        // Decorative UIA images do not supply labels. Keep every other sibling
        // in the count so competing text and unknown containers remain ambiguous.
        var parts = children(row).Select(child => (Node: child, Shape: describe(child)))
            .Where(part => part.Shape.Role != LabelRole.Image).ToArray();
        if (parts.Length == 0) return Match(name(row));
        if (parts.Length != 1) return Choice.Other;

        // Build 26300 puts the label one level below this specific UIA group.
        // Read names only from the list item and a single verified text label.
        var (label, shape) = parts[0];
        if (shape is ("NamedContainerAutomationPeer", LabelRole.Group)) {
            var content = children(label);
            if (content.Length != 1) return Choice.Other;
            label = content[0];
            shape = describe(label);
        }
        return shape is ("TextBlock", LabelRole.Text) ? Classify(name(row), [name(label)]) : Choice.Other;
    }

    public Choice Classify(string? name, IReadOnlyList<string> labels) {
        // A wrapper may decorate the accessible name. Never search it for a substring.
        if (labels.Count > 1) return Choice.Other;
        Choice row = Match(name);
        if (labels.Count == 0) return row;
        Choice label = Match(labels[0]);
        return row == Choice.Other || row == label ? label : Choice.Other;
    }

    private Choice Match(string? name) {
        if (string.IsNullOrWhiteSpace(name)) return Choice.Other;
        bool key = Keys.Contains(name, StringComparer.Ordinal);
        bool phone = Phones.Contains(name, StringComparer.Ordinal);
        if (key == phone) return Choice.Other;
        return key ? Choice.Key : Choice.Phone;
    }
}

internal sealed record Picker(PickerKind Kind, Choice[] Rows, Action? Select = null, Action? Next = null, Func<bool>? IsKeySelected = null) {
    public static bool CanShow(Picker? picker) => picker is { Rows.Length: > 0 };

    public static int UniqueKey(Choice[] rows) {
        int key = Array.IndexOf(rows, Choice.Key);
        return key == Array.LastIndexOf(rows, Choice.Key) ? key : -1;
    }

    public bool SameRows(Picker? other) => other != null && Kind == other.Kind && Rows.SequenceEqual(other.Rows);

    public bool CanChoose(ChooserOptions options) =>
        Select != null && (Kind != PickerKind.SaveLocation || options.ChooseSaveLocation) &&
        (options.PreferKey || (Rows.Length == 2 && Rows.Contains(Choice.Phone))) && UniqueKey(Rows) >= 0;
}
