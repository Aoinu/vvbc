using TMPro;
using UnityEditor;

namespace VVBC.Editor
{
    // The font core's UI is built with. It ships in core, so the builders do not depend on the
    // project's TMP Settings default font. (TextMesh Pro itself is an implicit dependency.)
    internal static class VVBCFonts
    {
        internal const string DefaultPath = "Packages/org.vvbc.core/Runtime/Fonts/LiberationSans/LiberationSans SDF.asset";

        internal static TMP_FontAsset Default => AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(DefaultPath);
    }
}
