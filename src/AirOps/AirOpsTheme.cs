using System;
using UnityEngine;

namespace WotsAirOps
{
    // Pure IMGUI dark-charcoal, coral-red telemetry bar, and warm-amber emphasis skin.
    public sealed class AirOpsTheme : IDisposable
    {
        public Texture2D BackdropDim { get; private set; }
        public Texture2D Shadow { get; private set; }
        public Texture2D WindowBg { get; private set; }
        public Texture2D TitleBarBg { get; private set; }
        public Texture2D RecessedBg { get; private set; }
        public Texture2D HeaderBg { get; private set; }
        public Texture2D RowEvenBg { get; private set; }
        public Texture2D RowOddBg { get; private set; }
        public Texture2D RowSelectedBg { get; private set; }
        public Texture2D DropdownBg { get; private set; }
        public Texture2D DropdownHoverBg { get; private set; }
        public Texture2D ButtonBg { get; private set; }
        public Texture2D ButtonHoverBg { get; private set; }
        public Texture2D ButtonActiveBg { get; private set; }
        public Texture2D ButtonDisabledBg { get; private set; }
        public Texture2D ButtonArmedBg { get; private set; }
        public Texture2D CloseHoverBg { get; private set; }
        public Texture2D BorderNormal { get; private set; }
        public Texture2D BorderBright { get; private set; }
        public Texture2D BorderDivider { get; private set; }
        public Texture2D BarRedFill { get; private set; }
        public Texture2D BarAmberFill { get; private set; }
        public Texture2D BarGreenFill { get; private set; }
        public Texture2D BarBlueFill { get; private set; }
        public Texture2D BarDangerFill { get; private set; }
        public Texture2D AccentAmber { get; private set; }

        public GUIStyle TitleText { get; private set; }
        public GUIStyle FieldLabel { get; private set; }
        public GUIStyle SectionLabel { get; private set; }
        public GUIStyle TableHeaderText { get; private set; }
        public GUIStyle BodyText { get; private set; }
        public GUIStyle BodyRightText { get; private set; }
        public GUIStyle SmallMutedText { get; private set; }
        public GUIStyle SmallDangerText { get; private set; }
        public GUIStyle SmallOkText { get; private set; }
        public GUIStyle BarLeftText { get; private set; }
        public GUIStyle BarRightText { get; private set; }
        public GUIStyle ButtonNormal { get; private set; }
        public GUIStyle ButtonEmphasis { get; private set; }
        public GUIStyle ButtonSelected { get; private set; }
        public GUIStyle ButtonArmed { get; private set; }
        public GUIStyle ButtonCompact { get; private set; }
        public GUIStyle CloseButtonStyle { get; private set; }
        public GUIStyle ComboLabel { get; private set; }
        public GUIStyle ComboArrow { get; private set; }
        public GUIStyle DropdownItem { get; private set; }
        public GUIStyle DropdownItemSelected { get; private set; }
        public GUIStyle TabNormal { get; private set; }
        public GUIStyle TabActive { get; private set; }
        public GUIStyle CellText { get; private set; }
        public GUIStyle CellCenterText { get; private set; }
        public GUIStyle SmallTintText { get; private set; }
        public GUIStyle CellTintText { get; private set; }
        public GUIStyle CellCenterTintText { get; private set; }

        public static readonly Color TextPrimary = new Color(0.910f, 0.929f, 0.949f, 1f);
        public static readonly Color TextMuted = new Color(0.690f, 0.725f, 0.765f, 1f);
        public static readonly Color TextAmber = new Color(0.925f, 0.655f, 0.365f, 1f);
        public static readonly Color TextRed = new Color(0.945f, 0.420f, 0.384f, 1f);
        public static readonly Color TextGreen = new Color(0.514f, 0.867f, 0.478f, 1f);
        public static readonly Color TextSky = new Color(0.530f, 0.805f, 0.960f, 1f);
        public static readonly Color TextDisabled = new Color(0.455f, 0.486f, 0.525f, 1f);

        private bool initialized;
        private Font boundFont;
        private float boundScale = -1f;

        public float Scale { get { return boundScale > 0f ? boundScale : 1f; } }

        static int FSize(float logical, float scale)
        {
            return Math.Max(11, (int)Math.Round(logical * scale));
        }

        static int IPad(float logical, float scale)
        {
            return Math.Max(1, (int)Math.Round(logical * scale));
        }

        static Texture2D Flat(Color c)
        {
            Texture2D t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.hideFlags = HideFlags.HideAndDontSave;
            t.SetPixel(0, 0, c);
            t.Apply(false, true);
            return t;
        }

        static GUIStyle MakeLabel(Font f, int size, Color color, TextAnchor align, FontStyle style = FontStyle.Normal, bool wrap = false)
        {
            GUIStyle s = new GUIStyle(GUI.skin.label);
            s.font = f;
            s.fontSize = size;
            s.fontStyle = style;
            s.alignment = align;
            s.wordWrap = wrap;
            s.clipping = TextClipping.Clip;
            s.padding = new RectOffset(0, 0, 0, 0);
            s.margin = new RectOffset(0, 0, 0, 0);
            s.normal.textColor = color;
            return s;
        }

        static GUIStyle MakeButton(Font f, int size, Color text, Color hoverText, Texture2D bg, Texture2D hoverBg, Texture2D activeBg, TextAnchor align, int padH, int padV, FontStyle style = FontStyle.Normal)
        {
            GUIStyle s = new GUIStyle(GUI.skin.button);
            s.font = f;
            s.fontSize = size;
            s.fontStyle = style;
            s.alignment = align;
            s.wordWrap = false;
            s.clipping = TextClipping.Clip;
            s.border = new RectOffset(0, 0, 0, 0);
            s.padding = new RectOffset(padH, padH, padV, padV);
            s.margin = new RectOffset(0, 0, 0, 0);
            s.normal.background = bg;
            s.normal.textColor = text;
            s.hover.background = hoverBg;
            s.hover.textColor = hoverText;
            s.active.background = activeBg;
            s.active.textColor = hoverText;
            return s;
        }

        public void Ensure(Font font, float scale = 1f)
        {
            float q = (float)Math.Round(Mathf.Clamp(scale, 0.75f, 2.4f) * 20f) / 20f;
            if (initialized && boundFont == font && Math.Abs(boundScale - q) < 0.001f) return;
            Dispose();
            boundFont = font;
            boundScale = q;

            BackdropDim = Flat(new Color(0.025f, 0.032f, 0.042f, 0.48f));
            Shadow = Flat(new Color(0f, 0f, 0f, 0.45f));
            WindowBg = Flat(new Color(0.145f, 0.157f, 0.176f, 0.99f));
            TitleBarBg = Flat(new Color(0.094f, 0.102f, 0.118f, 1f));
            RecessedBg = Flat(new Color(0.102f, 0.114f, 0.129f, 1f));
            HeaderBg = Flat(new Color(0.196f, 0.216f, 0.243f, 1f));
            RowEvenBg = Flat(new Color(0.106f, 0.118f, 0.133f, 1f));
            RowOddBg = Flat(new Color(0.125f, 0.137f, 0.157f, 1f));
            RowSelectedBg = Flat(new Color(0.173f, 0.196f, 0.227f, 1f));
            DropdownBg = Flat(new Color(0.114f, 0.125f, 0.145f, 0.99f));
            DropdownHoverBg = Flat(new Color(0.216f, 0.243f, 0.278f, 1f));
            ButtonBg = Flat(new Color(0.200f, 0.220f, 0.247f, 1f));
            ButtonHoverBg = Flat(new Color(0.259f, 0.286f, 0.322f, 1f));
            ButtonActiveBg = Flat(new Color(0.157f, 0.173f, 0.196f, 1f));
            ButtonDisabledBg = Flat(new Color(0.145f, 0.157f, 0.176f, 1f));
            CloseHoverBg = Flat(new Color(0.510f, 0.192f, 0.176f, 1f));
            BorderNormal = Flat(new Color(0.251f, 0.278f, 0.314f, 1f));
            BorderBright = Flat(new Color(0.353f, 0.388f, 0.435f, 1f));
            BorderDivider = Flat(new Color(0.212f, 0.235f, 0.267f, 1f));
            BarRedFill = Flat(new Color(0.741f, 0.302f, 0.255f, 1f));
            BarAmberFill = Flat(new Color(0.710f, 0.478f, 0.227f, 1f));
            BarGreenFill = Flat(new Color(0.298f, 0.545f, 0.337f, 1f));
            BarBlueFill = Flat(new Color(0.247f, 0.459f, 0.612f, 1f));
            BarDangerFill = Flat(new Color(0.651f, 0.204f, 0.176f, 1f));
            AccentAmber = Flat(TextAmber);
            ButtonArmedBg = Flat(new Color(TextAmber.r, TextAmber.g, TextAmber.b, 0.20f));

            int padH = IPad(q < 0.9f ? 3f : 6f, q);
            int padV = IPad(2f, q);
            int szTitle = FSize(14f, q);
            int szSection = FSize(13f, q);
            int szBody = FSize(12.5f, q);
            int szField = FSize(12f, q);
            int szSmall = FSize(11.5f, q);
            int szArrow = FSize(10f, q);

            TitleText = MakeLabel(font, szTitle, TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
            FieldLabel = MakeLabel(font, szField, TextMuted, TextAnchor.MiddleLeft);
            SectionLabel = MakeLabel(font, szSection, TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
            TableHeaderText = MakeLabel(font, szField, TextPrimary, TextAnchor.MiddleLeft);
            BodyText = MakeLabel(font, szBody, TextPrimary, TextAnchor.MiddleLeft);
            BodyRightText = MakeLabel(font, szBody, TextPrimary, TextAnchor.MiddleRight);
            SmallMutedText = MakeLabel(font, szSmall, TextMuted, TextAnchor.MiddleLeft);
            SmallDangerText = MakeLabel(font, szSmall, TextRed, TextAnchor.MiddleLeft);
            SmallOkText = MakeLabel(font, szSmall, TextGreen, TextAnchor.MiddleLeft);
            BarLeftText = MakeLabel(font, szBody, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            BarRightText = MakeLabel(font, szSmall, new Color(0.95f, 0.96f, 0.98f, 0.92f), TextAnchor.MiddleRight);
            CellText = MakeLabel(font, szBody, TextPrimary, TextAnchor.MiddleLeft);
            CellCenterText = MakeLabel(font, szBody, TextPrimary, TextAnchor.MiddleCenter);
            SmallTintText = MakeLabel(font, szSmall, Color.white, TextAnchor.MiddleLeft);
            CellTintText = MakeLabel(font, szBody, Color.white, TextAnchor.MiddleLeft);
            CellCenterTintText = MakeLabel(font, szBody, Color.white, TextAnchor.MiddleCenter);

            ButtonNormal = MakeButton(font, szBody, TextPrimary, Color.white, ButtonBg, ButtonHoverBg, ButtonActiveBg, TextAnchor.MiddleCenter, padH, padV);
            ButtonEmphasis = MakeButton(font, szBody, TextAmber, new Color(0.98f, 0.76f, 0.46f, 1f), ButtonBg, ButtonHoverBg, ButtonActiveBg, TextAnchor.MiddleCenter, padH, padV, FontStyle.Bold);
            ButtonSelected = MakeButton(font, szBody, TextAmber, Color.white, RowSelectedBg, ButtonHoverBg, ButtonActiveBg, TextAnchor.MiddleCenter, padH, padV, FontStyle.Bold);
            ButtonArmed = MakeButton(font, szBody, TextAmber, Color.white, ButtonArmedBg, ButtonHoverBg, ButtonActiveBg, TextAnchor.MiddleCenter, padH, padV, FontStyle.Bold);
            // The pause caption has to fit a fixed 104-unit slot even at minimum scale.
            int compactSize = Math.Min(szSmall, (int)Math.Round(12f * q));
            ButtonCompact = MakeButton(font, compactSize, TextPrimary, Color.white, ButtonBg, ButtonHoverBg, ButtonActiveBg, TextAnchor.MiddleCenter, IPad(3f, q), padV);
            CloseButtonStyle = MakeButton(font, szBody, TextPrimary, Color.white, ButtonBg, CloseHoverBg, BarDangerFill, TextAnchor.MiddleCenter, padH, padV, FontStyle.Bold);

            ComboLabel = MakeButton(font, szBody, TextPrimary, Color.white, RecessedBg, RowOddBg, RecessedBg, TextAnchor.MiddleLeft, padH, padV);
            ComboLabel.padding = new RectOffset(IPad(6f, q), IPad(26f, q), padV, padV);
            ComboArrow = MakeLabel(font, szArrow, TextPrimary, TextAnchor.MiddleCenter);

            DropdownItem = MakeButton(font, szBody, TextPrimary, Color.white, DropdownBg, DropdownHoverBg, RowSelectedBg, TextAnchor.MiddleLeft, padH, padV);
            DropdownItem.padding = new RectOffset(IPad(8f, q), IPad(8f, q), padV, padV);
            DropdownItemSelected = MakeButton(font, szBody, TextAmber, TextAmber, RowSelectedBg, DropdownHoverBg, RowSelectedBg, TextAnchor.MiddleLeft, padH, padV, FontStyle.Bold);
            DropdownItemSelected.padding = new RectOffset(IPad(8f, q), IPad(8f, q), padV, padV);

            TabNormal = MakeButton(font, szBody, TextMuted, TextPrimary, TitleBarBg, ButtonBg, WindowBg, TextAnchor.MiddleCenter, padH, padV);
            TabActive = MakeButton(font, szBody, TextPrimary, Color.white, WindowBg, WindowBg, WindowBg, TextAnchor.MiddleCenter, padH, padV, FontStyle.Bold);

            initialized = true;
        }

        public void DrawBorder(Rect r, Texture2D border)
        {
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 1f), border);
            GUI.DrawTexture(new Rect(r.x, r.y + r.height - 1f, r.width, 1f), border);
            GUI.DrawTexture(new Rect(r.x, r.y, 1f, r.height), border);
            GUI.DrawTexture(new Rect(r.x + r.width - 1f, r.y, 1f, r.height), border);
        }

        public void DrawBorderedRect(Rect r, Texture2D fill, Texture2D border)
        {
            GUI.DrawTexture(r, fill);
            DrawBorder(r, border);
        }

        public void DrawProgressBar(Rect r, float fraction, Texture2D fill, string leftText, string rightText = null)
        {
            GUI.DrawTexture(r, RecessedBg);
            float clamped = Mathf.Clamp(fraction, 0f, 1f);
            if (clamped > 0.001f && r.width > 2f && r.height > 2f)
            {
                float fillW = (float)Math.Round((r.width - 2f) * clamped);
                if (fillW > 0f)
                {
                    GUI.DrawTexture(new Rect(r.x + 1f, r.y + 1f, fillW, r.height - 2f), fill);
                }
            }
            DrawBorder(r, BorderNormal);
            float pad = (float)Math.Round(8f * Scale);
            Rect text = new Rect(r.x + pad, r.y, Math.Max(0f, r.width - pad * 2f), r.height);
            if (!string.IsNullOrEmpty(rightText))
            {
                float leftW = (float)Math.Floor(text.width * 0.35f);
                float rightX = text.x + leftW + pad;
                GUI.Label(new Rect(rightX, r.y, Math.Max(0f, text.xMax - rightX), r.height), rightText, BarRightText);
                text.width = leftW;
            }
            if (!string.IsNullOrEmpty(leftText)) GUI.Label(text, leftText, BarLeftText);
        }

        public bool DrawComboButton(Rect r, string text, bool isOpen, bool enabled)
        {
            bool prev = GUI.enabled;
            GUI.enabled = prev && enabled;
            bool clicked = GUI.Button(r, text ?? "", ComboLabel);
            float capW = (float)Math.Round(Mathf.Min(24f * Scale, r.width * 0.25f));
            Rect cap = new Rect(r.x + r.width - capW, r.y + 1f, capW - 1f, r.height - 2f);
            GUI.DrawTexture(cap, enabled ? HeaderBg : ButtonDisabledBg);
            GUI.DrawTexture(new Rect(cap.x, r.y + 1f, 1f, r.height - 2f), BorderNormal);
            GUI.Label(cap, isOpen ? "▲" : "▼", ComboArrow);
            DrawBorder(r, isOpen ? BorderBright : BorderNormal);
            GUI.enabled = prev;
            return clicked;
        }

        public bool DrawButton(Rect r, string text, GUIStyle style, bool enabled = true)
        {
            bool prev = GUI.enabled;
            GUI.enabled = prev && enabled;
            bool clicked = GUI.Button(r, text ?? "", style);
            DrawBorder(r, enabled ? BorderNormal : BorderDivider);
            if (style == ButtonArmed)
                GUI.DrawTexture(new Rect(r.x, r.y, 3f, r.height), AccentAmber);
            GUI.enabled = prev;
            return clicked;
        }

        public bool DrawTab(Rect r, string text, bool active)
        {
            bool clicked = GUI.Button(r, text ?? "", active ? TabActive : TabNormal);
            if (active)
            {
                GUI.DrawTexture(new Rect(r.x, r.y, r.width, 2f), AccentAmber);
                GUI.DrawTexture(new Rect(r.x, r.y, 1f, r.height), BorderNormal);
                GUI.DrawTexture(new Rect(r.x + r.width - 1f, r.y, 1f, r.height), BorderNormal);
            }
            return clicked;
        }

        public void DrawColoredLabel(Rect r, string text, GUIStyle style, Color color)
        {
            Color old = GUI.contentColor;
            GUI.contentColor = color;
            GUI.Label(r, text ?? "", style);
            GUI.contentColor = old;
        }

        public void Dispose()
        {
            Texture2D[] all = new[]
            {
                BackdropDim, Shadow, WindowBg, TitleBarBg, RecessedBg, HeaderBg,
                RowEvenBg, RowOddBg, RowSelectedBg, DropdownBg, DropdownHoverBg,
                ButtonBg, ButtonHoverBg, ButtonActiveBg, ButtonDisabledBg, ButtonArmedBg, CloseHoverBg,
                BorderNormal, BorderBright, BorderDivider,
                BarRedFill, BarAmberFill, BarGreenFill, BarBlueFill, BarDangerFill, AccentAmber
            };
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null) UnityEngine.Object.Destroy(all[i]);
            }
            BackdropDim = Shadow = WindowBg = TitleBarBg = RecessedBg = HeaderBg = null;
            RowEvenBg = RowOddBg = RowSelectedBg = DropdownBg = DropdownHoverBg = null;
            ButtonBg = ButtonHoverBg = ButtonActiveBg = ButtonDisabledBg = ButtonArmedBg = CloseHoverBg = null;
            BorderNormal = BorderBright = BorderDivider = null;
            BarRedFill = BarAmberFill = BarGreenFill = BarBlueFill = BarDangerFill = AccentAmber = null;
            initialized = false;
            boundFont = null;
            boundScale = -1f;
        }
    }
}
