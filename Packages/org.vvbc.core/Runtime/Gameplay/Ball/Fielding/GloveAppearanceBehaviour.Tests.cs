using Tsukimi;
using UnityEngine;

// The skin catalog and the choice per type. Sending and downloading are not covered here: a
// VRCUrl cannot be made or sent in tests (VRCUrl.Empty is not modelled) and images are not loaded.
public partial class GloveAppearanceBehaviour
{
    [TsukimiTest]
    public void EachTypeHasItsOwnRangeOfPresetSkins()
    {
        skinTextures = new Texture[5];
        skinStarts = new int[] { 0, 3 };
        skinCounts = new int[] { 3, 2 };
        skinNames = new string[] { "Tan", "Black", "", "Navy", "Red" };
        Assert.AreEqual(3, SkinCount(0));
        Assert.AreEqual(2, SkinCount(1));
        Assert.AreEqual(0, SkinCount(2), "a type without skins: only the model's own texture");
        Assert.AreEqual("Black", SkinName(0, 1));
        Assert.AreEqual("Skin 3", SkinName(0, 2), "an empty name");
        Assert.AreEqual("Red", SkinName(1, 1));
        skinCounts = new int[] { 3, 4 };
        Assert.AreEqual(2, SkinCount(1), "never past the end of the textures");
    }

    [TsukimiTest]
    public void AStoredSkinOutsideTheTypesRangeFallsBackToTheFirst()
    {
        skinTextures = new Texture[3];
        skinStarts = new int[] { 0 };
        skinCounts = new int[] { 3 };
        EnsureArrays();
        skinIndices[0] = 2;
        Assert.AreEqual(2, SkinIndexOf(0));
        skinIndices[0] = 7;
        Assert.AreEqual(0, SkinIndexOf(0));
        skinIndices[0] = -1;
        Assert.AreEqual(0, SkinIndexOf(0));
        Assert.AreEqual(0, SkinIndexOf(99), "a type outside the arrays");
    }

    [TsukimiTest]
    public void ACustomSkinNeedsAUrl()
    {
        EnsureArrays();
        customSkins[1] = true;
        Assert.IsFalse(HasUrl(1));
        Assert.IsFalse(CustomChosen(1), "switched on but without an image");
        Assert.IsFalse(CustomWanted(1));
        Assert.AreEqual("", UrlText(1));
        Assert.AreEqual(GloveBehaviour.MaxTypes, skinIndices.Length);
        Assert.AreEqual(GloveBehaviour.MaxTypes, customSkinUrls.Length);
    }
}
