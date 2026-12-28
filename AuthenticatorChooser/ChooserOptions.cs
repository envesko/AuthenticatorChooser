// Modified by Envesko to restrict automation to device pickers.
namespace AuthenticatorChooser;

internal readonly record struct ChooserOptions(bool PreferKey, bool ChooseSaveLocation, bool FastSignIn = false) {
    public const string PreferKeyFlag = "--skip-all-non-security-key-options";
    public const string SaveFlag = "--choose-save-location";
    public const string FastSignInFlag = "--fast-sign-in";

    public string StartupArguments => string.Join(" ", new[] {
        PreferKey ? PreferKeyFlag : null,
        ChooseSaveLocation ? SaveFlag : null,
        FastSignIn ? FastSignInFlag : null
    }.OfType<string>());
}
