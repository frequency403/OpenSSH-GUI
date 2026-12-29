using System.Collections;
using System.Globalization;
using System.Resources;
using OpenSSH_GUI.Dialogs.Resources;
using OpenSSH_GUI.Resources;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests;

public sealed class ResourceTests
{
    public static TheoryData<string> Resources => [nameof(StringsAndTexts), nameof(DialogTexts)];

    [Theory]
    [MemberData(nameof(Resources))]
    public void German_HasTheSameKeysAsEnglish(string name)
    {
        var manager = name == nameof(DialogTexts) ? DialogTexts.ResourceManager : StringsAndTexts.ResourceManager;

        Keys(manager, CultureInfo.GetCultureInfo("de")).ShouldBe(Keys(manager, CultureInfo.InvariantCulture));
    }

    private static string[] Keys(ResourceManager manager, CultureInfo culture) => manager.GetResourceSet(culture, true, false)!
        .Cast<DictionaryEntry>().Select(entry => (string)entry.Key).Order(StringComparer.Ordinal).ToArray();
}
