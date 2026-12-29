using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace VVBC.Simulation
{
    // Config / Stadium (menu.md, "Config"): each player chooses how their own client draws the ballpark. Every
    // model is pressed with every crowd, by the remote player and then by the master; the other client's ballpark
    // must stay as it is. The choices are saved, so each player ends on the ones the case began with.
    public partial class BallparkTests
    {
        const string SettingsCategory = MenuScreen + "/CategoryNavigation/CategorySettings";
        const string StadiumTab = MenuScreen + "/ContentHost/TabNavigation/SettingsTabs/TabStadium";
        const string StadiumPage = MenuScreen + "/ContentHost/PageHost/StadiumPage/Content";
        // By StadiumSettingsBehaviour's ids: the ballpark's objects and the page's buttons.
        static readonly string[] StadiumModels = { "High", "Low" }, StadiumCrowds = { "Crowd_Moving", "Crowd_Still", "Crowd_None" };
        static readonly string[] ModelButtons = { "Models/Choice1", "Models/Choice2" }, CrowdButtons = { "Crowds/Choice1", "Crowds/Choice2", "Crowds/Choice3" };

        [Category("Stadium")]
        public IEnumerator F6_S1_Stadium_EachPlayerChoosesTheirOwnView()
        {
            yield return Connect(Net.Agreement);
            foreach (int id in new[] { RemoteId, LocalId })
            {
                int other = id == LocalId ? RemoteId : LocalId;
                string others = StadiumOf(other);
                yield return SummonMenu(id);
                yield return Select(SettingsCategory, id);
                yield return Select(StadiumTab, id);
                yield return ExpectStadium("the choices the page opens on", id, 0, 0);
                // The first choices of a PC (0, 0) come last.
                for (int m = StadiumModels.Length - 1; m >= 0; m--)
                {
                    yield return SetToggle(StadiumPage + "/" + ModelButtons[m], true, id);
                    for (int c = 1; c <= StadiumCrowds.Length; c++)
                    {
                        int crowd = c % StadiumCrowds.Length;
                        yield return SetToggle(StadiumPage + "/" + CrowdButtons[crowd], true, id);
                        yield return ExpectStadium("pressed", id, m, crowd);
                        Assert.AreEqual(others, StadiumOf(other), $"P{other}'s ballpark after P{id}'s press");
                    }
                }
            }
            Pass();
        }

        // What one client has active: models, then the crowds of each model.
        static string StadiumOf(int id) => string.Join("+", StadiumModels.Where(m => ObjectOf("BallparkStadium/" + m, id).activeSelf)) + " " +
            string.Join(" ", StadiumModels.Select(m => m + ":" + string.Join("+", StadiumCrowds.Where(c => ObjectOf($"BallparkStadium/{m}/{c}", id).activeSelf))));

        static string PressedOf(string[] buttons, int id) =>
            string.Join("+", buttons.Where(b => ObjectOf(StadiumPage + "/" + b, id).GetComponent<Toggle>().isOn));

        IEnumerator ExpectStadium(string label, int id, int model, int crowd)
        {
            string crowdName = StadiumCrowds[crowd];
            string expected = $"{StadiumModels[model]} {string.Join(" ", StadiumModels.Select(m => m + ":" + crowdName))}, {ModelButtons[model]}, {CrowdButtons[crowd]}";
            string Actual() => $"{StadiumOf(id)}, {PressedOf(ModelButtons, id)}, {PressedOf(CrowdButtons, id)}";
            yield return Await($"P{id}'s ballpark, {label}: {expected}", () => Actual() == expected, Actual, 5);
        }
    }
}
