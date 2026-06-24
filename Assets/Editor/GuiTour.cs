using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Visible auto-tour for the GUI editor (invoked via -executeMethod GuiTour.Run).
/// Enters Play mode and drives the whole build/manage/settle flow on screen so it can be
/// watched live, capturing real Game-view frames (ScreenCapture works in the GUI editor).
/// Does NOT exit — leaves the editor in Play for free interaction afterwards.
/// </summary>
public static class GuiTour
{
    static double    _t0;
    static int       _phase;
    static HexTile   _demo, _demo2;
    static UIManager _ui;

    public static void Run()
    {
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions =
            EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
        Mark("launching");
    }

    static void Tick()
    {
        double t = EditorApplication.timeSinceStartup - _t0;
        try
        {
            if (_phase == 0 && EditorApplication.isPlaying && t > 3.0)
            {
                var gm = GameManager.Instance;
                if (gm != null) gm.SetPlayerName("Nika");
                var ov = GameObject.Find("NameOverlay"); if (ov != null) ov.SetActive(false);
                _ui = Object.FindFirstObjectByType<UIManager>();
                var grid0 = Object.FindFirstObjectByType<HexGrid>();
                _demo = grid0 != null ? grid0.GetCenterTile() : null;   // capital SITE (no armies until founded)
                Mark("playing");
                _phase = 1;
            }
            else if (_phase == 1 && t > 5.0)   // new start-flow: found the capital on the chosen hex
            { if (_demo != null) GameManager.Instance?.FoundCapital(_demo); Shot("1_found"); _phase = 2; }
            else if (_phase == 2 && t > 14.0)  // capital built (~8s) → pick an owned empty neighbour
            {
                var gm = GameManager.Instance;
                _demo2 = null;
                var grp = gm != null ? gm.CastleTile?.Group : null;
                if (grp != null)
                    foreach (var m in grp.Members)
                        if (!m.HasSettlement && m.IsPassable) { _demo2 = m; break; }
                Shot("2_capital"); _phase = 3;
            }
            else if (_phase == 3 && t > 15.0)  // build a Small Town on the owned empty hex
            { if (_demo2 != null) GameManager.Instance?.StartSettlement(SettleKind.Town, _demo2); _phase = 4; }
            else if (_phase == 4 && t > 31.0)  // town tier-1 built (~15s) → upgrade it
            {
                if (_demo2 != null && GameManager.Instance.CanUpgradeSettlement(_demo2))
                    GameManager.Instance.StartUpgrade(_demo2);
                Shot("3_town"); _phase = 5;
            }
            else if (_phase == 5 && t > 33.0)
            { Shot("4_upgrading"); Mark("done"); _phase = 6; }
            // phase 6: leave running for free interaction
        }
        catch (System.Exception e) { Mark("error p" + _phase + ": " + e.Message); _phase++; }
    }

    static void Shot(string name)
    {
        ScreenCapture.CaptureScreenshot($"/tmp/tour_{name}.png", 1);
        Mark("shot " + name);
    }

    static void Mark(string s)
    {
        try { System.IO.File.WriteAllText("/tmp/guitour.txt", s + "\n"); } catch { }
        Debug.Log("[GuiTour] " + s);
    }

    static void Call(object o, string method, params object[] args)
    {
        if (o == null) return;
        var m = o.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        if (m != null) m.Invoke(o, args);
    }
}
