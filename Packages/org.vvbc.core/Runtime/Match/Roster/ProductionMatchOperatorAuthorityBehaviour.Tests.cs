using Tsukimi;
using VRC.SDKBase;

public partial class ProductionMatchOperatorAuthorityBehaviour
{
    [TsukimiTest]
    public void TheReasonOfAChange()
    {
        Assert.AreEqual(ReasonInitial, ChangeReason(0, false));
        Assert.AreEqual(ReasonClaim, ChangeReason(3, false));
        Assert.AreEqual(ReasonLeave, ChangeReason(3, true));
    }

    [TsukimiTest]
    public void LogLinesAreJson()
    {
        Assert.AreEqual("[VVBC-EVT] {\"fmt\":1,\"comp\":\"authority\",\"ev\":\"authority.claim\",\"sv\":1,\"rt\":12.500,\"st\":-0.250,\"obs\":4,\"req\":1}",
            EvtLine("authority", "claim", 12.5, -0.25, 4, "\"req\":1"));
        Assert.AreEqual("[VVBC-EVT] {\"fmt\":1,\"comp\":\"session\",\"ev\":\"session.start\",\"sv\":1,\"rt\":0.000,\"st\":1.250,\"obs\":0}",
            EvtLine("session", "start", 0.0, 1.25, 0, ""));
        Assert.AreEqual("\"a\\\"b\\\\c\\nd\"", JsonString("a\"b\\c\nd"));
        Assert.AreEqual("null", JsonString(null));
    }

    [TsukimiTest]
    public void NobodyIsTheUmpireWithoutAToken()
    {
        token = null;
        VRCPlayerApi master = Mimic.Join();
        Assert.IsFalse(IsReady());
        Assert.IsFalse(IsMatchOperator(master.playerId));
        Assert.AreEqual(0, GetUmpireId());
        Assert.AreEqual(0, GetAuthorityGeneration());
        Assert.IsFalse(_SubmitClaim());
    }
}
