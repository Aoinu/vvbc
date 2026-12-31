using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // Settings / Sound (crowd-audio.md, "Personal volume"): the umpire calls and the play sounds follow the
    // sliders of the player who moved them, the other client's do not, and the values are kept.
    public partial class BallparkTests
    {
        const string SoundTab = MenuScreen + "/ContentHost/TabNavigation/SettingsTabs/TabSound";
        const string SoundPage = MenuScreen + "/ContentHost/PageHost/SoundPage/Content";

        [Category("Displays")]
        public IEnumerator F0_S1_Menu_SoundVolumes()
        {
            yield return Connect(Net.Agreement);
            int id = LocalId, other = RemoteId;
            UdonBehaviour SettingsOf(int player) => At("VVBCMainMenu/Menu/Logic/VVBCSoundSettings", "CrowdSoundSettingsBehaviour", player);
            AudioSource Calls(int player) => (AudioSource)UmpireCall(player).GetProgramVariable("audioSource");
            Slider SliderOf(string name) => (Slider)SettingsOf(id).GetProgramVariable(name + "Slider");
            var ball = MainBall(id);
            var wind = (AudioSource)ball.GetProgramVariable("windAudio");
            var bounce = (AudioSource)ball.GetProgramVariable("impactAudio");
            yield return Await("the player's objects are there", () => { var own = Networking.GetPlayerObjects(Player(id)); return own != null && own.Any(g => g); });
            batterId = id;
            var bat = BatContactEffects(id);
            var glove = In(PlayerProgram(Player(id), "GloveBehaviour"), id);
            Assert.That(bat && glove, "the player's bat and glove");
            int tag = 0;

            yield return SummonMenu(id);
            yield return Select(SettingsCategory, id);
            yield return Select(SoundTab, id);
            var page = ObjectOf(SoundPage, id);
            yield return Await("Sound page shown", () => page.activeInHierarchy);
            foreach (var name in new[] { "ambient", "reactions", "organ", "umpire", "play" })
            {
                Assert.That(SliderOf(name) && SliderOf(name).gameObject.activeInHierarchy, name + " slider in sight");
                Assert.AreEqual(100f, SliderOf(name).value, name + " starts at 100 %");
            }

            IEnumerator Hear(float percent)
            {
                float part = percent / 100f;
                SliderOf("umpire").value = percent;
                SliderOf("play").value = percent;
                yield return null;
                Assert.AreEqual(part, Calls(id).volume, 0.001f, "umpire calls");
                Assert.AreEqual(1f, Calls(other).volume, 0.001f, "umpire calls on the other client");
                Assert.AreEqual(1f, (float)SettingsOf(other).GetProgramVariable("playVolume"), 0.001f, "play sounds on the other client");
                Call(bat, "PlayLocalContact", Vector3.zero, 1f, 100f, false, 0);
                float contact = ((AudioSource)bat.GetProgramVariable("contactAudio")).volume;
                Call(glove, "PlayCatch", Vector3.zero, 80f, false, true);
                var catches = ((Array)glove.GetProgramVariable("catchAudioSources")).Cast<AudioSource>().Select(s => s.volume).ToArray();
                var feedback = TagFeedback(id);
                Call(feedback, "PlayConfirmed", 990, id, ++tag, Vector3.zero, 0.0, id, 0.0);
                float tagged = ((AudioSource)feedback.GetProgramVariable("sound")).volume, full = (float)feedback.GetProgramVariable("volume");
                Record($"play sounds at {percent} %", $"contact {part:0.00}, catch {part:0.00}, tag {full * part:0.00}",
                    $"contact {contact:0.00}, catch {string.Join("/", catches.Select(v => v.ToString("0.00")))}, tag {tagged:0.00}");
                Assert.AreEqual((float)bat.GetProgramVariable("contactMaxVolume") * part, contact, 0.001f, "bat contact");
                Assert.That(catches.Any(v => Mathf.Abs(v - (float)glove.GetProgramVariable("catchMaxVolume") * part) < 0.001f), "glove catch");
                Assert.AreEqual(full * part, tagged, 0.001f, "tag contact");
                yield return new WaitForSeconds(1f);
            }
            yield return Hear(100f);
            yield return Hear(50f);
            Assert.That(PlayerData.TryGetFloat(Player(id), "vvbc.volume.umpire", out float umpire) && umpire == 50f, "the umpire volume is kept");
            Assert.That(PlayerData.TryGetFloat(Player(id), "vvbc.volume.play", out float play) && play == 50f, "the play volume is kept");

            // A machine's pitches: the wind and the bounce at half, then none.
            float windFull = (float)ball.GetProgramVariable("windMaxVolume"), windTop = 0f, bounceTop = 0f;
            int flights = 0, flight = (int)ball.GetProgramVariable("flightSequence");
            void Listen()
            {
                windTop = Mathf.Max(windTop, wind.volume);
                if (bounce.isPlaying) bounceTop = Mathf.Max(bounceTop, bounce.volume);
                int now = (int)ball.GetProgramVariable("flightSequence");
                if (now != flight && (bool)ball.GetProgramVariable("flying")) { flight = now; flights++; }
            }
            yield return ShowMachine(true, id);
            yield return RunMachine(true, id);
            yield return Await("a pitch's wind and bounce are heard", () => { Listen(); return windTop > 0f && bounceTop > 0f; },
                () => $"wind {windTop:0.000}, bounce {bounceTop:0.000}, flights {flights}", 60);
            Record("ball at 50 %", $"wind up to {windFull / 2f:0.000}, bounce up to 0.5", $"wind {windTop:0.000}, bounce {bounceTop:0.000}");
            Assert.That(windTop <= windFull / 2f + 0.001f && bounceTop <= 0.501f, "the ball's sounds at half");

            yield return Hear(0f);
            yield return Await("the ball in the air has come down", () => !(bool)ball.GetProgramVariable("flying"), null, 30);
            windTop = bounceTop = 0f;
            flights = 0;
            yield return Await("two more pitches", () => { Listen(); return flights >= 2 && !(bool)ball.GetProgramVariable("flying"); }, () => "flights " + flights, 60);
            Record("ball at 0 %", "wind 0, bounce 0", $"wind {windTop:0.000}, bounce {bounceTop:0.000}");
            Assert.That(windTop == 0f && bounceTop == 0f, "the ball is silent");
            yield return RunMachine(false, id);
            Pass();
        }
    }
}
