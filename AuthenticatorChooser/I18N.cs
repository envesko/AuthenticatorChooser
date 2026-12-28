// Modified by Envesko for exact picker labels and optional system resources.
using AuthenticatorChooser.Resources;
using System.Globalization;
using System.Runtime.InteropServices;
using Workshell.PE;
using Workshell.PE.Resources;
using Workshell.PE.Resources.Strings;

namespace AuthenticatorChooser;

internal static partial class I18N {

    internal static PickerLabels Labels { get; }

    private static readonly IReadOnlyList<string> LOCALE_NAMES = getCurrentSystemLocaleNames()
        .Prepend(CultureInfo.CurrentUICulture.Name).Prepend(CultureInfo.CurrentCulture.Name)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static readonly IDictionary<string, PortableExecutableImage?> DLL_CACHE          = new Dictionary<string, PortableExecutableImage?>();
    private static readonly IDictionary<(string, int), StringTable?>      STRING_TABLE_CACHE = new Dictionary<(string, int), StringTable?>();

    static I18N() {
        StringTableResource.Register();
        string systemRoot = Environment.SystemDirectory;

        try {
            Labels = new PickerLabels(
                LegacyTitles: getStrings(nameof(LocalizedStrings.signInWithYourPasskey), webAuthnMuiPath, 4, 53),
                Titles: getStrings(nameof(LocalizedStrings.chooseAPasskey), webAuthnMuiPath, 67, 1057),
                LegacySaveTitles: getPeFileStrings(webAuthnMuiPath, 4, 52).Append("Choose where to save this passkey").ToList(),
                SaveTitles: getPeFileStrings(webAuthnMuiPath, 67, 1056).Append("Choose where to save your passkey").ToList(),
                Keys: getStrings(nameof(LocalizedStrings.securityKey), fidoCredProvMuiPath, 15, 230),
                Phones: getStrings(nameof(LocalizedStrings.smartphone), fidoCredProvMuiPath, 15, 231));
        } finally {
            foreach (var file in DLL_CACHE.Values) file?.Dispose();
            STRING_TABLE_CACHE.Clear();
            DLL_CACHE.Clear();
        }

        string fidoCredProvMuiPath(string locale) => Path.Combine(systemRoot, locale, "fidocredprov.dll.mui");
        string webAuthnMuiPath(string locale) => Path.Combine(systemRoot, locale, "webauthn.dll.mui");
    }

    // #18: A preferred language pack may have no MUI file. Include compiled fallbacks.
    private static IList<string> getStrings(string resource, Func<string, string> library, int table, int entry) =>
        LOCALE_NAMES.Select(locale => LocalizedStrings.ResourceManager.GetString(resource, CultureInfo.GetCultureInfo(locale)))
            .OfType<string>().Concat(getPeFileStrings(library, table, entry)).Distinct(StringComparer.Ordinal).ToList();

    private static IEnumerable<string> getPeFileStrings(Func<string, string> libraryPath, int stringTableId, int stringTableEntryId) =>
        LOCALE_NAMES.Select(locale => getPeFileString(libraryPath(locale), stringTableId, stringTableEntryId)).OfType<string>();

    private static string? getPeFileString(string peFile, int stringTableId, int stringTableEntryId) {
        try {
            if (!STRING_TABLE_CACHE.TryGetValue((peFile, stringTableId), out StringTable? stringTable)) {
                if (!DLL_CACHE.TryGetValue(peFile, out PortableExecutableImage? file)) {
                    try {
                        file = PortableExecutableImage.FromFile(peFile);
                    } catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
                    DLL_CACHE.Add(peFile, file);
                }

                if (file != null) {
                    ResourceType?        stringTables        = ResourceCollection.Get(file).FirstOrDefault(type => type.Id == ResourceType.String);
                    StringTableResource? stringTableResource = stringTables?.FirstOrDefault(resource => resource.Id == stringTableId) as StringTableResource;
                    if (stringTableResource?.Languages.Any() == true) stringTable = stringTableResource.GetTable(stringTableResource.Languages[0]); // #2: use the table's language, not always English
                }

                STRING_TABLE_CACHE.Add((peFile, stringTableId), stringTable);
            }

            return stringTable?.FirstOrDefault(entry => entry.Id == stringTableEntryId)?.Value;
        } catch (Exception ex) when (ex is PortableExecutableImageException or IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    private static unsafe string[] getCurrentSystemLocaleNames() {
        const uint MUI_LANGUAGE_NAME = 8;
        int        bufferSize        = 0;
        if (!getSystemPreferredUILanguages(MUI_LANGUAGE_NAME, out _, null, ref bufferSize) || bufferSize <= 0) return [];
        char[] buffer = new char[bufferSize];
        fixed (char* bufferStart = buffer) {
            if (!getSystemPreferredUILanguages(MUI_LANGUAGE_NAME, out _, bufferStart, ref bufferSize)) return [];
        }
        return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// <para><see href="https://learn.microsoft.com/en-us/windows/win32/intl/user-interface-language-management#system-ui-language"/></para>
    /// <para><see href="https://learn.microsoft.com/en-us/windows/win32/api/winnls/nf-winnls-getsystempreferreduilanguages"/></para>
    /// </summary>
    [LibraryImport("Kernel32.dll", EntryPoint = "GetSystemPreferredUILanguages", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool getSystemPreferredUILanguages(uint flags, out uint languageCount, char* resultBuffer, ref int resultBufferLength);

}
