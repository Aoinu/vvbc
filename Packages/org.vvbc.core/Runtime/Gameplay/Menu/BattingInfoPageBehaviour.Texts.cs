// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

namespace VVBC.Menu
{
    public partial class BattingInfoPageBehaviour
    {
        public const int TextEarly = 0;
        public const int TextLate = 1;
        public const int TextLeft = 2;
        public const int TextRight = 3;

        [UnityEngine.HideInInspector]
        public string[] texts =
        {
            "{0} ms early",
            "{0} ms late",
            "{0}° left",
            "{0}° right",
        };
    }
}
