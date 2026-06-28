using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HYBRID parchment UI theme — central palette / fonts / sprite tokens for the
/// code-built uGUI. The whole point is that the visual defaults live HERE (parsed
/// once, lazily cached) so the helper methods in UIManager route every panel /
/// text / button through one place. Everything degrades gracefully: if a Resources
/// sprite or font is missing, callers fall back to flat palette colours and never NRE.
///
/// Theme intent: DARK INK on LIGHT PAPER (the inverse of the old dark-navy look).
/// </summary>
public static class ParchmentTheme
{
    // ── Palette (hex → Color32) — see docs/PARCHMENT_ASSETS.md ─────────────────
    static Color Hex(string h)
    {
        // accepts "RRGGBB" or "#RRGGBB"
        if (h.Length > 0 && h[0] == '#') h = h.Substring(1);
        byte r = (byte)System.Convert.ToInt32(h.Substring(0, 2), 16);
        byte g = (byte)System.Convert.ToInt32(h.Substring(2, 2), 16);
        byte b = (byte)System.Convert.ToInt32(h.Substring(4, 2), 16);
        return new Color32(r, g, b, 255);
    }

    public static readonly Color PaperFill   = Hex("E8D9B5"); // panel fill
    public static readonly Color PaperMid    = Hex("D9C7A0"); // secondary paper
    public static readonly Color PaperEdge   = Hex("C9B381"); // paper edge
    public static readonly Color Inset       = Hex("B89F73"); // trough / inset
    public static readonly Color InsetDeep   = Hex("9C8557"); // deeper trough
    public static readonly Color InkPrimary  = Hex("2A2118"); // titles / strong text
    public static readonly Color InkBody     = Hex("3E3327"); // body text
    public static readonly Color InkDim      = Hex("6B5C45"); // secondary / disabled
    public static readonly Color FrameKeyline= Hex("3D2E18"); // thin ink keyline
    public static readonly Color Walnut      = Hex("5A4326"); // frame wood
    public static readonly Color WaxRed      = Hex("8C2F22"); // destructive / seal
    public static readonly Color WaxRedHover = Hex("A83B2C");
    public static readonly Color Gilt        = Hex("B8860B"); // gold accent
    public static readonly Color GiltBright  = Hex("D4A437");
    public static readonly Color Forest      = Hex("4E6B33"); // positive / confirm
    public static readonly Color ForestHover = Hex("5E7D3E");
    public static readonly Color Glow        = Hex("E8C56A"); // low-alpha highlight

    // ── Fonts (lazy, cached; fall back to built-in if missing) ─────────────────
    static Font _titleFont, _bodyFont, _builtin;
    static bool _titleTried, _bodyTried;

    static Font Builtin
    {
        get
        {
            if (_builtin == null)
            {
                _builtin = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (_builtin == null) _builtin = Resources.GetBuiltinResource<Font>("Arial.ttf");
            }
            return _builtin;
        }
    }

    /// <summary>Cinzel for titles ≥20px / Bold. Falls back to built-in.</summary>
    public static Font TitleFont
    {
        get
        {
            if (!_titleTried) { _titleFont = Resources.Load<Font>("Fonts/Cinzel"); _titleTried = true; }
            return _titleFont != null ? _titleFont : Builtin;
        }
    }

    /// <summary>EB Garamond for body ≤16px. Falls back to built-in.</summary>
    public static Font BodyFont
    {
        get
        {
            if (!_bodyTried) { _bodyFont = Resources.Load<Font>("Fonts/EBGaramond"); _bodyTried = true; }
            return _bodyFont != null ? _bodyFont : Builtin;
        }
    }

    // ── Sprite tokens (lazy, cached; robust loader, graceful null) ─────────────
    static Texture2D Tex(string p)
    {
        var s = Resources.Load<Sprite>(p);
        if (s != null) return s.texture;
        return Resources.Load<Texture2D>(p);
    }

    static Sprite Sliced(string p, float borderFrac)
    {
        var t = Tex(p);
        if (t == null) return null;
        float b = t.width * borderFrac;
        var border = new Vector4(b, b, b, b);
        return Sprite.Create(t, new Rect(0, 0, t.width, t.height),
            new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect, border);
    }

    static Sprite Plain(string p)
    {
        var t = Tex(p);
        if (t == null) return null;
        return Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(.5f, .5f), 100f);
    }

    static Sprite _panelFrame, _paperBg, _headerBanner, _waxSeal, _cornerOrn;
    static bool _frameTried, _paperTried, _bannerTried, _waxTried, _cornerTried;

    /// <summary>Ornate walnut+gilt 9-slice frame for hero panels (transparent centre).</summary>
    public static Sprite PanelFrame
    {
        get { if (!_frameTried) { _panelFrame = Sliced("Parchment/frame_ornate", 0.14f); _frameTried = true; } return _panelFrame; }
    }

    /// <summary>Parchment grain panel background (stretched/tiled, tint toward PaperFill).</summary>
    public static Sprite PaperBg
    {
        get { if (!_paperTried) { _paperBg = Plain("Parchment/parchment_grain"); _paperTried = true; } return _paperBg; }
    }

    /// <summary>Torn-scroll title banner (fixed, not tiled).</summary>
    public static Sprite HeaderBanner
    {
        get { if (!_bannerTried) { _headerBanner = Plain("Parchment/header_banner"); _bannerTried = true; } return _headerBanner; }
    }

    /// <summary>Heraldic crimson wax seal — army-accent / confirm token.</summary>
    public static Sprite WaxSeal
    {
        get { if (!_waxTried) { _waxSeal = Plain("Parchment/wax_seal"); _waxTried = true; } return _waxSeal; }
    }

    /// <summary>Filigree corner ornament set.</summary>
    public static Sprite CornerOrnament
    {
        get { if (!_cornerTried) { _cornerOrn = Plain("Parchment/corner_ornament"); _cornerTried = true; } return _cornerOrn; }
    }

    // ── Accent mapping ─────────────────────────────────────────────────────────
    // Map a legacy button/outline colour hint to a parchment accent. Blue-ish →
    // neutral parchment; red-ish → WaxRed; green-ish → Forest; gold/yellow → Gilt.
    public enum Accent { Neutral, Wax, Forest, Gilt }

    public static Accent ClassifyAccent(Color c)
    {
        float r = c.r, g = c.g, b = c.b;
        // gold / yellow: high r & g, low-ish b
        if (r > 0.55f && g > 0.5f && b < 0.45f) return Accent.Gilt;
        // red: r dominant
        if (r > g + 0.12f && r > b + 0.12f) return Accent.Wax;
        // green: g dominant
        if (g > r + 0.08f && g > b + 0.05f) return Accent.Forest;
        // blue-ish / grey / navy → neutral parchment
        return Accent.Neutral;
    }

    public static Color AccentFill(Accent a)
    {
        switch (a)
        {
            case Accent.Wax:    return WaxRed;
            case Accent.Forest: return Forest;
            case Accent.Gilt:   return Gilt;
            default:            return PaperEdge; // neutral parchment button face
        }
    }

    /// <summary>
    /// Map a legacy (usually light-on-dark) TEXT colour to a readable parchment
    /// ink. Saturated semantic colours keep their meaning (red→WaxRed warning,
    /// green→Forest positive); everything light/neutral/gold becomes dark ink so
    /// it reads on paper. Used to flip the many explicit `.color =` overrides.
    /// </summary>
    public static Color TextInk(Color legacy)
    {
        switch (ClassifyAccent(legacy))
        {
            case Accent.Wax:    return WaxRed;
            case Accent.Forest: return Forest;
            default:            return InkBody; // neutral + gold → dark ink
        }
    }

    public static Color AccentText(Accent a)
    {
        // dark ink on neutral parchment; light parchment on the saturated accents
        return a == Accent.Neutral ? InkPrimary : PaperFill;
    }

    /// <summary>
    /// Darken a bright "identity" colour (e.g. a per-resource HUD hue) into a
    /// readable heraldic tint that keeps its hue but reads as dark-on-paper.
    /// </summary>
    public static Color OnPaper(Color c)
    {
        return Color.Lerp(c, InkPrimary, 0.55f);
    }

    // ── StylePanel: paper background + ornate frame (hero) or ink keyline ───────
    /// <summary>
    /// Apply the parchment look to a panel that already has an Image. Sets the
    /// parchment-grain background tinted toward PaperFill (flat PaperFill if the
    /// grain sprite is missing). If hero and the ornate frame loaded, overlays a
    /// stretched 9-slice frame child; otherwise adds a thin FrameKeyline outline.
    /// </summary>
    public static void StylePanel(GameObject panel, bool hero)
    {
        if (panel == null) return;
        var img = panel.GetComponent<Image>();
        if (img == null) img = panel.AddComponent<Image>();

        var bg = PaperBg;
        if (bg != null)
        {
            img.sprite = bg;
            img.type   = Image.Type.Simple; // grain has no border; stretch the whole texture
            img.color  = new Color(PaperFill.r, PaperFill.g, PaperFill.b, Mathf.Max(img.color.a, 0.97f));
        }
        else
        {
            img.sprite = null;
            img.color  = new Color(PaperFill.r, PaperFill.g, PaperFill.b, Mathf.Max(img.color.a, 0.97f));
        }

        if (hero && PanelFrame != null)
        {
            // avoid double-adding the frame on rebuilds
            var existing = panel.transform.Find("_ParchFrame");
            if (existing == null)
            {
                var fgo = new GameObject("_ParchFrame");
                fgo.transform.SetParent(panel.transform, false);
                var rt = fgo.AddComponent<RectTransform>();
                rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
                rt.pivot = new Vector2(.5f, .5f);
                rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
                var fi = fgo.AddComponent<Image>();
                fi.sprite = PanelFrame;
                fi.type   = Image.Type.Sliced;
                fi.fillCenter = false;
                fi.raycastTarget = false;
                // The sprite's 9-slice border is ~143px; render it as a slim ~28px ornate band so it
                // doesn't swallow panel content. Hero panels using this must keep a ≥30px content margin.
                fi.pixelsPerUnitMultiplier = 5f;
                fgo.transform.SetAsLastSibling();
            }
        }
        else
        {
            AddKeyline(panel, FrameKeyline);
        }
    }

    /// <summary>Thin ink keyline outline (the parchment replacement for bright-blue outlines).</summary>
    public static void AddKeyline(GameObject go, Color color)
    {
        if (go == null) return;
        var ol = go.GetComponent<Outline>();
        if (ol == null) ol = go.AddComponent<Outline>();
        ol.effectColor    = color;
        ol.effectDistance = new Vector2(2, -2);
    }
}
