using Tsukimi;

public partial class PerkPlayersPageBehaviour
{
    [TsukimiTest]
    public void RowIsBuffsThenGrantsThenDebuffs()
    {
        // Effective selection: paid (in force) first, then grants.
        int[] effective = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.SpinII, PerkCatalog.ControlDebuff, PerkCatalog.HomingI, PerkCatalog.CatchRadiusI };
        int[] row = new int[CardIcons];
        int written = OrderRow(effective, 5, 3, row);
        Assert.AreEqual(5, written);
        Assert.AreEqual(PerkCatalog.SpinII, row[0]);
        Assert.AreEqual(PerkCatalog.HomingI, row[1]);
        Assert.AreEqual(PerkCatalog.CatchRadiusI, row[2]);
        Assert.AreEqual(PerkCatalog.MaxSpeedDebuff, row[3]);
        Assert.AreEqual(PerkCatalog.ControlDebuff, row[4]);
        Assert.AreEqual(0, row[5]);
        int[] small = new int[2];
        Assert.AreEqual(2, OrderRow(effective, 5, 3, small), "cut at the row");
        Assert.AreEqual(0, OrderRow(effective, 0, 0, row), "nothing in force");
        Assert.AreEqual(0, row[0]);
    }

    [TsukimiTest]
    public void EveryIconSaysItsStage()
    {
        Assert.AreEqual("I", StageText(PerkCatalog.HomingI, "DOWN"));
        Assert.AreEqual("II", StageText(PerkCatalog.TimingII, "DOWN"));
        Assert.AreEqual("III", StageText(PerkCatalog.CatchRadiusIII, "DOWN"));
        Assert.AreEqual("DOWN", StageText(PerkCatalog.MaxSpeedDebuff, "DOWN"));
        Assert.AreEqual("ON", StageText(PerkCatalog.Bunt, "DOWN"), "one stage only");
        Assert.AreEqual("", StageText(0, "DOWN"), "an unused icon");
    }

    [TsukimiTest]
    public void Texts()
    {
        Assert.AreEqual("27 / 30 pt", PointsText(27, 30, true));
        Assert.AreEqual("31 / 30 pt   <color=#FF7366>INVALID</color>", PointsText(31, 30, false));
        Assert.AreEqual("1 PLAYER", HeaderText(1));
        Assert.AreEqual("12 PLAYERS", HeaderText(12));
    }
}
