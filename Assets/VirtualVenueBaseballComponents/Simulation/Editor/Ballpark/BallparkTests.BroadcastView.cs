using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Simulation
{
    // The broadcast of a match case in the Game view (clientsim-simulation.md). A case that plays a match
    // calls OfferBroadcastView once every client has joined; the local client then runs the broadcast, as a
    // streamer would, and its picture covers the player's view. The menu switches it, also during a case.
    // Nothing is shown and no broadcast runs without a window (batch mode).
    public partial class BallparkTests
    {
        const string BroadcastViewMenu = "VVBC/Simulation/Show Broadcast in Match Tests";
        const string BroadcastViewKey = "VVBC.Simulation.BroadcastView";

        // Both live for one Play Mode session: every case reloads the domain.
        static UdonBehaviour viewedBroadcast;
        static GameObject broadcastView;

        static bool BroadcastViewOn => EditorPrefs.GetBool(BroadcastViewKey, true) && !Application.isBatchMode;

        [MenuItem(BroadcastViewMenu)]
        static void SwitchBroadcastView()
        {
            EditorPrefs.SetBool(BroadcastViewKey, !EditorPrefs.GetBool(BroadcastViewKey, true));
            ApplyBroadcastView();
        }

        [MenuItem(BroadcastViewMenu, true)]
        static bool ShowBroadcastViewState()
        {
            Menu.SetChecked(BroadcastViewMenu, EditorPrefs.GetBool(BroadcastViewKey, true));
            return true;
        }

        void OfferBroadcastView()
        {
            viewedBroadcast = At("VVBCBroadcast/Logic/Controller", "BroadcastControllerBehaviour");
            ApplyBroadcastView();
            StartBroadcastWatch();
            Record("broadcast in the Game view", "-", BroadcastViewOn ? "on" : "off");
        }

        static void ApplyBroadcastView()
        {
            if (!Application.isPlaying || !viewedBroadcast) return;
            if (broadcastView) UnityEngine.Object.Destroy(broadcastView);
            Call(viewedBroadcast, BroadcastViewOn ? "StartBroadcast" : "StopBroadcast");
            if (BroadcastViewOn) broadcastView = BroadcastCanvas((Texture)viewedBroadcast.GetProgramVariable("feed"));
        }

        // The picture at its own aspect on black, over everything else in the Game view. It takes no clicks.
        // Outside the played scene, whose root objects the cases look up by name.
        static GameObject BroadcastCanvas(Texture feed)
        {
            var root = new GameObject("Simulation Broadcast View", typeof(Canvas));
            UnityEngine.Object.DontDestroyOnLoad(root);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
            Fill(root.transform, "Black", null).color = Color.black;
            var picture = Fill(root.transform, "Feed", feed);
            // Opaque: blended graphics can leave the alpha of the picture below 1, which would show as dark.
            picture.material = new Material(Shader.Find("Unlit/Texture"));
            var fitter = picture.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = (float)feed.width / feed.height;
            return root;
        }

        static RawImage Fill(Transform parent, string name, Texture texture)
        {
            var image = new GameObject(name, typeof(RawImage)).GetComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return image;
        }
    }
}
