// Modified by Envesko to restrict automation to device pickers.
namespace AuthenticatorChooser;

internal readonly record struct ChooserOptions(bool PreferKey, bool ChooseSaveLocation) {
    public const string PreferKeyFlag = "--skip-all-non-security-key-options";
    public const string SaveFlag = "--choose-save-location";

    public string StartupArguments => string.Join(" ", new[] {
        PreferKey ? PreferKeyFlag : null,
        ChooseSaveLocation ? SaveFlag : null
    }.OfType<string>());
}
