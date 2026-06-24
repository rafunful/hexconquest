using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// One-shot headless play test (invoked via -executeMethod HeadlessPlaytest.Run).
/// Boots the scene, enables gameplay, drives the REAL build/manage flow via reflection,
/// and captures frames that INCLUDE the screen-space UI (by binding the overlay canvas
/// to the capture camera). Records runtime errors. Editor-only; not shipped.
/// </summary>
public static class HeadlessPlaytest
{
    const string ScenePath  = "Assets/Scenes/SampleScene.unity";
    const string ShotManage = "/tmp/hexconquest_a_managebtn.png";
    const string ShotPanel  = "/tmp/hexconquest_b_panel.png";
    const string ShotMenu   = "/tmp/hexconquest_c_menu.png";
    const string ResultPath = "/tmp/hexconquest_playtest_result.txt";

    const int W = 1600, H = 900;

    static readonly List<string> _errors = new List<string>();
    static double  _t0;
    static int     _phase;
    static HexTile _demo, _t1, _t2, _t3;
    static UIManager _ui;

    public static void Run()
    {
        Application.logMessageReceived += OnLog;
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions =
            EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
        EditorSceneManager.OpenScene(ScenePath);
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    static void OnLog(string c, string s, LogType t)
    {
        if (t == LogType.Error || t == LogType.Exception || t == LogType.Assert)
            _errors.Add("[" + t + "] " + c + "\n" + s);
    }

    static void Tick()
    {
        double t = EditorApplication.timeSinceStartup - _t0;
        try
        {
            if (_phase == 0 && EditorApplication.isPlaying && t > 3.0)
            {
                var gm = GameManager.Instance;
                if (gm != null) gm.SetPlayerName("Tester");
                var ov = GameObject.Find("NameOverlay"); if (ov != null) ov.SetActive(false);
                _ui = Object.FindFirstObjectByType<UIManager>();

                // No capital is pre-placed now (P1 found-capital flow). Claim the centre group
                // and force-build a Capital / Town / Keep for a visual smoke test (bypasses cost).
                var grid = Object.FindFirstObjectByType<HexGrid>();
                var cg   = grid != null ? grid.GetCenterGroup() : null;
                var list = new System.Collections.Generic.List<HexTile>();
                if (cg != null) { cg.SetOwned(true); foreach (var m in cg.Members) list.Add(m); }
                _t1 = list.Count > 0 ? list[0] : null;
                _t2 = list.Count > 1 ? list[1] : null;
                _t3 = list.Count > 2 ? list[2] : null;

                if (_t1 != null) BuildAt(_t1, SettleKind.Capital, 5);
                if (_t2 != null) BuildAt(_t2, SettleKind.Town,    3);
                if (_t3 != null) BuildAt(_t3, SettleKind.Keep,    5);
                _phase = 1;
            }
            else if (_phase == 1 && t > 4.0) { FocusClose(_t1); CaptureWithUI(ShotManage); _phase = 2; }  // Town
            else if (_phase == 2 && t > 4.8) { FocusClose(_t2); CaptureWithUI(ShotPanel);  _phase = 3; }  // City
            else if (_phase == 3 && t > 5.6) { FocusClose(_t3); CaptureWithUI(ShotMenu);   _phase = 4; }  // Castle
            else if (_phase == 4 && t > 6.4)   // wide overview to verify biome variety across the map
            {
                var cam = Camera.main;
                if (cam != null) { cam.orthographicSize = 70f; cam.transform.position = new Vector3(-94f,159f,-94f); }
                _phase = 5;
            }
            else if (_phase == 5 && t > 7.2) { CaptureWithUI("/tmp/hexconquest_d_wide.png"); _phase = 6; }
            else if (_phase == 6 && t > 7.8) Finish();
            else if (t > 30.0) Finish();
        }
        catch (System.Exception e) { _errors.Add("[tick p" + _phase + "] " + e); _phase++; }
    }

    // Force a settlement to a built tier without paying (visual test helper).
    static void BuildAt(HexTile t, SettleKind kind, int tier)
    {
        t.SetSettlementConstruction(kind, 1, 0.01f);
        t.SetSettlementBuilt(tier);
    }

    static void FocusClose(HexTile tile)
    {
        var cam = Camera.main;
        if (cam == null || tile == null) return;
        cam.orthographicSize   = 6.5f;
        cam.transform.position = tile.transform.position - cam.transform.forward * 60f;
    }

    // Render the main camera AND the overlay UI into a PNG (binds canvas to the camera).
    static void CaptureWithUI(string path)
    {
        // Under -nographics there is no graphics device → cam.Render() crashes natively.
        // Skip rendering in that mode; this run is then a pure logic/runtime smoke test.
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;

        var cam = Camera.main;
        if (cam == null) { _errors.Add("[shot] no camera for " + path); return; }

        Canvas canvas = null;
        foreach (var c in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            if (c.GetComponent<UnityEngine.UI.CanvasScaler>() != null) { canvas = c; break; }

        RenderMode pMode = RenderMode.ScreenSpaceOverlay; Camera pCam = null; float pPlane = 100f;
        if (canvas != null)
        {
            pMode = canvas.renderMode; pCam = canvas.worldCamera; pPlane = canvas.planeDistance;
            canvas.renderMode   = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera  = cam;
            canvas.planeDistance = cam.nearClipPlane + 5f;
            Canvas.ForceUpdateCanvases();
        }

        var rt = new RenderTexture(W, H, 24);
        var pTarget = cam.targetTexture; var pActive = RenderTexture.active;
        cam.targetTexture = rt; cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0); tex.Apply();
        cam.targetTexture = pTarget; RenderTexture.active = pActive;
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);

        if (canvas != null)
        {
            canvas.renderMode = pMode; canvas.worldCamera = pCam; canvas.planeDistance = pPlane;
        }
    }

    static void Call(object o, string method, params object[] args)
    {
        if (o == null) { _errors.Add("[reflect] null target for " + method); return; }
        var m = o.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        if (m == null) { _errors.Add("[reflect] no method " + method); return; }
        m.Invoke(o, args);
    }

    static void Finish()
    {
        EditorApplication.update -= Tick;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("playmode_errors=" + _errors.Count);
        sb.AppendLine("manage=" + Sz(ShotManage) + " panel=" + Sz(ShotPanel) + " menu=" + Sz(ShotMenu));
        foreach (var e in _errors) sb.AppendLine("----\n" + e);
        File.WriteAllText(ResultPath, sb.ToString());
        EditorApplication.Exit(_errors.Count > 0 ? 1 : 0);
    }

    static string Sz(string p) => File.Exists(p) ? new FileInfo(p).Length + "b" : "MISSING";
}
