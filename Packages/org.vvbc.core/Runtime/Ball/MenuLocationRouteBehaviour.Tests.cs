using Tsukimi;

public partial class MenuLocationRouteBehaviour
{
    [TsukimiTest]
    public void NoMoundOrLaneIsNoRoute()
    {
        mounds = new ManualPitchBehaviour[0];
        lanes = new HomePlateSetBehaviour[0];
        menuRouteKind = 9;
        _UpdateMenuRoute();
        Assert.AreEqual(RouteNone, menuRouteKind);
    }
}
