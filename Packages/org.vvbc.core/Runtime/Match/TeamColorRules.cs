// The team colour patterns (docs/development/team-colors.md): their names, which two can play each other,
// and the roles of the colours the screens use. The colours themselves are in StadiumColorsBehaviour.
public static class TeamColorRules
{
    public const int PatternCount = 18;
    // A new instance: Home orange, Away blue.
    public const int DefaultAway = 6;
    public const int DefaultHome = 0;

    // What a colour is for. The shaders (VVBCBackScreenMovie.cginc, StadiumTeamColors.cginc of the
    // stadium) and Tools/VVBC.TeamColors use the same order.
    public const int RoleSurface = 0;    // a large area in the team's colour
    public const int RoleStripe = 1;     // stripes on it
    public const int RoleOnSurface = 2;  // letters on it
    public const int RolePanel = 3;      // a dark area behind white letters
    public const int RoleSide = 4;       // a smaller area beside dark ones
    public const int RoleOnSide = 5;     // letters on it
    public const int RoleAccent = 6;     // letters, numbers and marks on dark
    public const int RoleRow = 7;        // a lit row behind white letters
    public const int RoleRowQuiet = 8;   // the same row, not lit
    public const int RoleBandDark = 9;   // LED bands: the dark end of the glow
    public const int RoleBandPeak = 10;  // its bright middle
    public const int RoleBandWord = 11;  // words on the glow
    public const int RoleCloth = 12;     // the crowd: clothes, caps, towels
    public const int RoleOnCloth = 13;   // letters and lines on them
    public const int RoleDarkCloth = 14; // the ground of the dark uniform
    public const int RoleOnDarkCloth = 15;
    public const int RoleCount = 16;

    private const int GroupBlue = 1;
    private const int GroupDark = 2;

    public static bool ValidPattern(int pattern) { return pattern >= 0 && pattern < PatternCount; }

    // Patterns of one group cannot be told apart from far away; 0 = none.
    public static int GroupOf(int pattern)
    {
        if (pattern >= 6 && pattern <= 9) return GroupBlue;                       // BLUE, NAVY GOLD, NAVY RED, OCEAN
        return pattern == 13 || pattern == 15 || pattern == 16 ? GroupDark : 0;   // FOREST, BROWN, BLACK
    }

    // The two teams can wear these patterns against each other.
    public static bool CanMeet(int one, int other)
    {
        if (!ValidPattern(one) || !ValidPattern(other) || one == other) return false;
        int group = GroupOf(one);
        return group == 0 || group != GroupOf(other);
    }

    public static string PatternName(int pattern)
    {
        switch (pattern)
        {
            case 0: return "ORANGE";
            case 1: return "YELLOW";
            case 2: return "RED";
            case 3: return "CRIMSON";
            case 4: return "PINK";
            case 5: return "PURPLE";
            case 6: return "BLUE";
            case 7: return "NAVY GOLD";
            case 8: return "NAVY RED";
            case 9: return "OCEAN";
            case 10: return "SKY";
            case 11: return "TEAL";
            case 12: return "GREEN";
            case 13: return "FOREST";
            case 14: return "GOLD";
            case 15: return "BROWN";
            case 16: return "BLACK";
            case 17: return "WHITE";
        }
        return "";
    }
}
