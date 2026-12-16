#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public class GuiStyleBatchEditor : EditorWindow
{
    private enum ElementFilter
    {
        All,
        Buttons,
        TextOnly,
        ImagesAndBackgrounds
    }

    private enum PropertyCategory
    {
        Font,
        FontSize,
        TextColor,
        FontStyle,
        Alignment,
        LineSpacing,
        ImageColor,
        ImageSprite,
        RoundedSprite,
        ButtonColors
    }

    private enum ColorFillMode
    {
        Solid,
        Gradient
    }

    private enum GradientKind
    {
        Linear,
        FourCorner
    }

    private enum GradientDirection
    {
        Horizontal,
        Vertical,
        DiagonalDown,
        DiagonalUp,
        CustomAngle
    }

    [Serializable]
    private struct GradientSpec
    {
        public ColorFillMode FillMode;
        public GradientKind Kind;
        public GradientDirection Direction;
        public float AngleDegrees;
        [Range(0.05f, 0.95f)] public float FadeMidpoint;
        [Range(0.05f, 1.0f)] public float FadeSpread;

        public Color SolidColor;
        public Color StartColor;
        public Color EndColor;

        // Four-corner colors (used when Kind == FourCorner)
        public Color TopLeft;
        public Color TopRight;
        public Color BottomLeft;
        public Color BottomRight;

        public static GradientSpec FromSolid(Color c)
        {
            return new GradientSpec
            {
                FillMode = ColorFillMode.Solid,
                Kind = GradientKind.Linear,
                Direction = GradientDirection.Vertical,
                AngleDegrees = 90f,
                FadeMidpoint = 0.5f,
                FadeSpread = 1f,
                SolidColor = c,
                StartColor = c,
                EndColor = c * 0.75f,
                TopLeft = c,
                TopRight = c,
                BottomLeft = c * 0.75f,
                BottomRight = c * 0.75f
            };
        }

        public Vector2 GetDirectionVector()
        {
            float rad;
            switch (Direction)
            {
                case GradientDirection.Horizontal:
                    return Vector2.right;
                case GradientDirection.Vertical:
                    return Vector2.down;
                case GradientDirection.DiagonalDown:
                    return new Vector2(1f, -1f).normalized;
                case GradientDirection.DiagonalUp:
                    return new Vector2(1f, 1f).normalized;
                case GradientDirection.CustomAngle:
                default:
                    rad = AngleDegrees * Mathf.Deg2Rad;
                    return new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)).normalized;
            }
        }

        public float EvaluateFactor(float u, float v)
        {
            // u in [0..1] left->right, v in [0..1] bottom->top
            Vector2 dir = GetDirectionVector();
            Vector2 centered = new Vector2(u - 0.5f, v - 0.5f);
            float proj = Vector2.Dot(centered, dir); // roughly [-0.707..0.707]
            float rawT = Mathf.Clamp01(proj + 0.5f);

            float halfWidth = Mathf.Clamp(FadeSpread * 0.5f, 0.025f, 0.5f);
            float edge0 = Mathf.Clamp01(FadeMidpoint - halfWidth);
            float edge1 = Mathf.Clamp01(FadeMidpoint + halfWidth);
            if (Mathf.Approximately(edge0, edge1))
            {
                return rawT >= FadeMidpoint ? 1f : 0f;
            }
            return Mathf.SmoothStep(edge0, edge1, rawT);
        }

        public VertexGradient ToVertexGradient()
        {
            if (Kind == GradientKind.FourCorner)
            {
                return new VertexGradient(TopLeft, TopRight, BottomLeft, BottomRight);
            }

            // Evaluate 4 corners using u (0=left, 1=right) and v (0=bottom, 1=top)
            float tBL = EvaluateFactor(0f, 0f);
            float tTL = EvaluateFactor(0f, 1f);
            float tTR = EvaluateFactor(1f, 1f);
            float tBR = EvaluateFactor(1f, 0f);

            return new VertexGradient(
                Color.Lerp(StartColor, EndColor, tTL),
                Color.Lerp(StartColor, EndColor, tTR),
                Color.Lerp(StartColor, EndColor, tBL),
                Color.Lerp(StartColor, EndColor, tBR)
            );
        }

        public Color SampleColor(float u, float v)
        {
            if (FillMode == ColorFillMode.Solid)
            {
                return SolidColor;
            }

            if (Kind == GradientKind.FourCorner)
            {
                Color top = Color.Lerp(TopLeft, TopRight, u);
                Color bottom = Color.Lerp(BottomLeft, BottomRight, u);
                return Color.Lerp(bottom, top, v);
            }

            float t = EvaluateFactor(u, v);
            return Color.Lerp(StartColor, EndColor, t);
        }

        public string BuildSignature()
        {
            if (FillMode == ColorFillMode.Solid)
            {
                return $"S_{ColorUtility.ToHtmlStringRGBA(SolidColor)}";
            }
            if (Kind == GradientKind.FourCorner)
            {
                return $"FC_{ColorUtility.ToHtmlStringRGBA(TopLeft)}_{ColorUtility.ToHtmlStringRGBA(TopRight)}_{ColorUtility.ToHtmlStringRGBA(BottomLeft)}_{ColorUtility.ToHtmlStringRGBA(BottomRight)}";
            }
            return $"L_{Direction}_{AngleDegrees:0.#}_M{FadeMidpoint:0.##}_Sp{FadeSpread:0.##}_{ColorUtility.ToHtmlStringRGBA(StartColor)}_{ColorUtility.ToHtmlStringRGBA(EndColor)}";
        }
    }

    private class PropertyGroupEntry
    {
        public string Key;
        public string Label;
        public string CurrentSummary;
        public List<GameObject> Objects = new List<GameObject>();
        public bool Foldout;
        public bool Enabled = true;

        // Original detected values
        public TMP_FontAsset OriginalTmpFont;
        public Font OriginalLegacyFont;
        public float OriginalFloat;
        public Color OriginalColor = Color.white;
        public FontStyles OriginalTmpStyle = FontStyles.Normal;
        public UnityEngine.FontStyle OriginalLegacyStyle = UnityEngine.FontStyle.Normal;
        public TextAlignmentOptions OriginalTmpAlignment = TextAlignmentOptions.Center;
        public TextAnchor OriginalLegacyAlignment = TextAnchor.MiddleCenter;
        public Sprite OriginalSprite;
        public ColorBlock OriginalButtonColors = ColorBlock.defaultColorBlock;

        // Editable target values
        public TMP_FontAsset TmpFontValue;
        public Font LegacyFontValue;
        public float FloatValue;
        public GradientSpec GradientValue = GradientSpec.FromSolid(Color.white);
        public FontStyles TmpStyleValue = FontStyles.Normal;
        public UnityEngine.FontStyle LegacyStyleValue = UnityEngine.FontStyle.Normal;
        public TextAlignmentOptions TmpAlignmentValue = TextAlignmentOptions.Center;
        public TextAnchor LegacyAlignmentValue = TextAnchor.MiddleCenter;
        public Sprite SpriteValue;
        public int CornerRadiusValue = 20;
        public ColorBlock ButtonColorsValue = ColorBlock.defaultColorBlock;
        public GradientSpec ButtonNormalGradient = GradientSpec.FromSolid(Color.white);
    }

    [SerializeField] private GameObject rootObject;
    [SerializeField] private ElementFilter elementFilter = ElementFilter.All;

    // Master toggles + auto-populated defaults from first matching element
    [SerializeField] private bool applyFont;
    [SerializeField] private TMP_FontAsset defaultTmpFont;
    [SerializeField] private Font defaultLegacyFont;

    [SerializeField] private bool applyFontSize;
    [SerializeField] private float defaultFontSize;

    [SerializeField] private bool applyTextColor;
    [SerializeField] private GradientSpec defaultTextGradient = GradientSpec.FromSolid(Color.white);

    [SerializeField] private bool applyFontStyle;
    [SerializeField] private FontStyles defaultTmpStyle = FontStyles.Normal;
    [SerializeField] private UnityEngine.FontStyle defaultLegacyStyle = UnityEngine.FontStyle.Normal;

    [SerializeField] private bool applyAlignment;
    [SerializeField] private TextAlignmentOptions defaultTmpAlignment = TextAlignmentOptions.Center;
    [SerializeField] private TextAnchor defaultLegacyAlignment = TextAnchor.MiddleCenter;

    [SerializeField] private bool applyLineSpacing;
    [SerializeField] private float defaultLineSpacing;

    [SerializeField] private bool applyImageColor;
    [SerializeField] private GradientSpec defaultImageGradient = GradientSpec.FromSolid(Color.white);

    [SerializeField] private bool applyImageSprite;
    [SerializeField] private Sprite defaultSprite;

    [SerializeField] private bool generateRoundedSprite;
    [SerializeField] private int roundedTextureSize = 128;
    [SerializeField] private int defaultCornerRadiusPx = 20;
    [SerializeField] private Color roundedSpriteTint = Color.white;
    [SerializeField] private string generatedSpriteFolder = "Assets/GeneratedUISprites";

    [SerializeField] private bool applyButtonColors;
    [SerializeField] private ColorBlock defaultButtonColors = ColorBlock.defaultColorBlock;
    [SerializeField] private GradientSpec defaultButtonNormalGradient = GradientSpec.FromSolid(Color.white);

    private readonly Dictionary<PropertyCategory, List<PropertyGroupEntry>> _categoryGroups =
        new Dictionary<PropertyCategory, List<PropertyGroupEntry>>();

    private Vector2 _scrollPos;

    [MenuItem("Tools/KershVRC/VRChat UI/GUI Style Batch Editor")]
    public static void OpenWindow()
    {
        GuiStyleBatchEditor window = GetWindow<GuiStyleBatchEditor>("GUI Style Batch Editor");
        window.minSize = new Vector2(490, 720);
        if (window.rootObject == null && Selection.activeGameObject != null)
        {
            window.rootObject = Selection.activeGameObject;
        }
        window.RebuildAllGroups();
    }

    private void OnEnable()
    {
        if (rootObject != null)
        {
            RebuildAllGroups();
        }
    }

    private void OnSelectionChange()
    {
        if (rootObject == null && Selection.activeGameObject != null)
        {
            rootObject = Selection.activeGameObject;
            RebuildAllGroups();
            Repaint();
        }
    }

    private void OnGUI()
    {
        _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

        DrawTargetSection();
        EditorGUILayout.Space(8);

        DrawTextOptions();
        EditorGUILayout.Space(8);

        DrawVisualAndButtonOptions();
        EditorGUILayout.Space(12);

        DrawApplyBar();

        EditorGUILayout.EndScrollView();
    }

    private void DrawTargetSection()
    {
        EditorGUILayout.LabelField("1. Target Hierarchy", EditorStyles.boldLabel);

        EditorGUI.BeginChangeCheck();
        rootObject = (GameObject)EditorGUILayout.ObjectField("Root Object", rootObject, typeof(GameObject), true);
        elementFilter = (ElementFilter)EditorGUILayout.EnumPopup("Element Filter", elementFilter);
        bool changed = EditorGUI.EndChangeCheck();

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Use Selected GameObject", GUILayout.Height(22)))
        {
            rootObject = Selection.activeGameObject;
            changed = true;
        }
        if (GUILayout.Button("Scan / Refresh Current Values", GUILayout.Height(22)))
        {
            changed = true;
        }
        EditorGUILayout.EndHorizontal();

        if (changed)
        {
            RebuildAllGroups();
        }
    }

    private void DrawTextOptions()
    {
        EditorGUILayout.LabelField("2. Text Formatting", EditorStyles.boldLabel);

        // Font
        EditorGUI.BeginChangeCheck();
        applyFont = EditorGUILayout.ToggleLeft("Change Font", applyFont);
        if (EditorGUI.EndChangeCheck() && applyFont) EnsureGroupsBuilt(PropertyCategory.Font);
        if (applyFont)
        {
            DrawGroupBox(PropertyCategory.Font,
                () =>
                {
                    defaultTmpFont = (TMP_FontAsset)EditorGUILayout.ObjectField("Detected / Default TMP Font", defaultTmpFont, typeof(TMP_FontAsset), false);
                    defaultLegacyFont = (Font)EditorGUILayout.ObjectField("Detected / Default Legacy Font", defaultLegacyFont, typeof(Font), false);
                },
                g =>
                {
                    g.TmpFontValue = (TMP_FontAsset)EditorGUILayout.ObjectField("New TMP Font", g.TmpFontValue, typeof(TMP_FontAsset), false);
                    g.LegacyFontValue = (Font)EditorGUILayout.ObjectField("New Legacy Font", g.LegacyFontValue, typeof(Font), false);
                });
        }

        // Font Size
        EditorGUI.BeginChangeCheck();
        applyFontSize = EditorGUILayout.ToggleLeft("Change Font Size", applyFontSize);
        if (EditorGUI.EndChangeCheck() && applyFontSize) EnsureGroupsBuilt(PropertyCategory.FontSize);
        if (applyFontSize)
        {
            DrawGroupBox(PropertyCategory.FontSize,
                () => defaultFontSize = EditorGUILayout.FloatField("Detected / Default Size", defaultFontSize),
                g => g.FloatValue = EditorGUILayout.FloatField("New Size", g.FloatValue));
        }

        // Text Color + Gradient
        EditorGUI.BeginChangeCheck();
        applyTextColor = EditorGUILayout.ToggleLeft("Change Text Color / Gradient", applyTextColor);
        if (EditorGUI.EndChangeCheck() && applyTextColor) EnsureGroupsBuilt(PropertyCategory.TextColor);
        if (applyTextColor)
        {
            DrawGroupBox(PropertyCategory.TextColor,
                () => defaultTextGradient = DrawGradientSpecField("Default Text Fill", defaultTextGradient),
                g => g.GradientValue = DrawGradientSpecField("New Text Fill", g.GradientValue));
        }

        // Font Style
        EditorGUI.BeginChangeCheck();
        applyFontStyle = EditorGUILayout.ToggleLeft("Change Font Style", applyFontStyle);
        if (EditorGUI.EndChangeCheck() && applyFontStyle) EnsureGroupsBuilt(PropertyCategory.FontStyle);
        if (applyFontStyle)
        {
            DrawGroupBox(PropertyCategory.FontStyle,
                () =>
                {
                    defaultTmpStyle = (FontStyles)EditorGUILayout.EnumFlagsField("Detected / Default TMP Style", defaultTmpStyle);
                    defaultLegacyStyle = (UnityEngine.FontStyle)EditorGUILayout.EnumPopup("Detected / Default Legacy Style", defaultLegacyStyle);
                },
                g =>
                {
                    g.TmpStyleValue = (FontStyles)EditorGUILayout.EnumFlagsField("New TMP Style", g.TmpStyleValue);
                    g.LegacyStyleValue = (UnityEngine.FontStyle)EditorGUILayout.EnumPopup("New Legacy Style", g.LegacyStyleValue);
                });
        }

        // Alignment
        EditorGUI.BeginChangeCheck();
        applyAlignment = EditorGUILayout.ToggleLeft("Change Alignment", applyAlignment);
        if (EditorGUI.EndChangeCheck() && applyAlignment) EnsureGroupsBuilt(PropertyCategory.Alignment);
        if (applyAlignment)
        {
            DrawGroupBox(PropertyCategory.Alignment,
                () =>
                {
                    defaultTmpAlignment = (TextAlignmentOptions)EditorGUILayout.EnumPopup("Detected / Default TMP Align", defaultTmpAlignment);
                    defaultLegacyAlignment = (TextAnchor)EditorGUILayout.EnumPopup("Detected / Default Legacy Align", defaultLegacyAlignment);
                },
                g =>
                {
                    g.TmpAlignmentValue = (TextAlignmentOptions)EditorGUILayout.EnumPopup("New TMP Align", g.TmpAlignmentValue);
                    g.LegacyAlignmentValue = (TextAnchor)EditorGUILayout.EnumPopup("New Legacy Align", g.LegacyAlignmentValue);
                });
        }

        // Line Spacing
        EditorGUI.BeginChangeCheck();
        applyLineSpacing = EditorGUILayout.ToggleLeft("Change Line Spacing", applyLineSpacing);
        if (EditorGUI.EndChangeCheck() && applyLineSpacing) EnsureGroupsBuilt(PropertyCategory.LineSpacing);
        if (applyLineSpacing)
        {
            DrawGroupBox(PropertyCategory.LineSpacing,
                () => defaultLineSpacing = EditorGUILayout.FloatField("Detected / Default Spacing", defaultLineSpacing),
                g => g.FloatValue = EditorGUILayout.FloatField("New Spacing", g.FloatValue));
        }
    }

    private void DrawVisualAndButtonOptions()
    {
        EditorGUILayout.LabelField("3. Backgrounds, Rounded Corners & Buttons", EditorStyles.boldLabel);

        // Image / Background Color + Gradient
        EditorGUI.BeginChangeCheck();
        applyImageColor = EditorGUILayout.ToggleLeft("Change Background / Image Color or Gradient", applyImageColor);
        if (EditorGUI.EndChangeCheck() && applyImageColor) EnsureGroupsBuilt(PropertyCategory.ImageColor);
        if (applyImageColor)
        {
            DrawGroupBox(PropertyCategory.ImageColor,
                () => defaultImageGradient = DrawGradientSpecField("Default Background / Image Fill", defaultImageGradient),
                g => g.GradientValue = DrawGradientSpecField("New Background / Image Fill", g.GradientValue));
        }

        // Image Sprite
        EditorGUI.BeginChangeCheck();
        applyImageSprite = EditorGUILayout.ToggleLeft("Change Image Sprite", applyImageSprite);
        if (EditorGUI.EndChangeCheck() && applyImageSprite) EnsureGroupsBuilt(PropertyCategory.ImageSprite);
        if (applyImageSprite)
        {
            DrawGroupBox(PropertyCategory.ImageSprite,
                () => defaultSprite = (Sprite)EditorGUILayout.ObjectField("Detected / Default Sprite", defaultSprite, typeof(Sprite), false),
                g => g.SpriteValue = (Sprite)EditorGUILayout.ObjectField("New Sprite", g.SpriteValue, typeof(Sprite), false));
        }

        // Rounded Corners
        EditorGUI.BeginChangeCheck();
        generateRoundedSprite = EditorGUILayout.ToggleLeft("Change Rounded Corners (Generate 9-Slice Sprite)", generateRoundedSprite);
        if (EditorGUI.EndChangeCheck() && generateRoundedSprite) EnsureGroupsBuilt(PropertyCategory.RoundedSprite);
        if (generateRoundedSprite)
        {
            DrawGroupBox(PropertyCategory.RoundedSprite,
                () =>
                {
                    roundedTextureSize = EditorGUILayout.IntSlider("Texture Size (px)", roundedTextureSize, 64, 512);
                    int maxR = Mathf.Max(2, roundedTextureSize / 2 - 2);
                    defaultCornerRadiusPx = EditorGUILayout.IntSlider("Default Radius (px)", Mathf.Clamp(defaultCornerRadiusPx, 1, maxR), 1, maxR);
                    roundedSpriteTint = EditorGUILayout.ColorField("Sprite Bake Tint", roundedSpriteTint);
                    generatedSpriteFolder = EditorGUILayout.TextField("Save Folder", generatedSpriteFolder);
                },
                g =>
                {
                    int maxR = Mathf.Max(2, roundedTextureSize / 2 - 2);
                    g.CornerRadiusValue = EditorGUILayout.IntSlider("Corner Radius (px)", Mathf.Clamp(g.CornerRadiusValue, 1, maxR), 1, maxR);
                });
        }

        // Button Colors + Gradient Normal Sprite
        EditorGUI.BeginChangeCheck();
        applyButtonColors = EditorGUILayout.ToggleLeft("Change Button Colors / Gradient", applyButtonColors);
        if (EditorGUI.EndChangeCheck() && applyButtonColors) EnsureGroupsBuilt(PropertyCategory.ButtonColors);
        if (applyButtonColors)
        {
            DrawGroupBox(PropertyCategory.ButtonColors,
                () =>
                {
                    defaultButtonColors = DrawColorBlockFields("Detected / Default Button Colors", defaultButtonColors);
                    defaultButtonNormalGradient = DrawGradientSpecField("Default Button Background Fill", defaultButtonNormalGradient);
                },
                g =>
                {
                    g.ButtonColorsValue = DrawColorBlockFields("New Button Colors", g.ButtonColorsValue);
                    g.ButtonNormalGradient = DrawGradientSpecField("New Button Background Fill", g.ButtonNormalGradient);
                });
        }
    }

    private GradientSpec DrawGradientSpecField(string title, GradientSpec spec)
    {
        EditorGUILayout.BeginVertical("helpbox");
        EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);

        spec.FillMode = (ColorFillMode)EditorGUILayout.EnumPopup("Fill Mode", spec.FillMode);

        if (spec.FillMode == ColorFillMode.Solid)
        {
            spec.SolidColor = EditorGUILayout.ColorField("Solid Color", spec.SolidColor);
        }
        else
        {
            spec.Kind = (GradientKind)EditorGUILayout.EnumPopup("Gradient Type", spec.Kind);

            if (spec.Kind == GradientKind.Linear)
            {
                spec.Direction = (GradientDirection)EditorGUILayout.EnumPopup("Direction", spec.Direction);
                if (spec.Direction == GradientDirection.CustomAngle)
                {
                    spec.AngleDegrees = EditorGUILayout.Slider("Angle (deg)", spec.AngleDegrees, -180f, 180f);
                }
                spec.FadeMidpoint = EditorGUILayout.Slider("Fade Position", spec.FadeMidpoint, 0.05f, 0.95f);
                spec.FadeSpread = EditorGUILayout.Slider("Fade Softness", spec.FadeSpread, 0.05f, 1.0f);
                spec.StartColor = EditorGUILayout.ColorField("Start Color", spec.StartColor);
                spec.EndColor = EditorGUILayout.ColorField("End Color", spec.EndColor);
            }
            else
            {
                spec.TopLeft = EditorGUILayout.ColorField("Top-Left", spec.TopLeft);
                spec.TopRight = EditorGUILayout.ColorField("Top-Right", spec.TopRight);
                spec.BottomLeft = EditorGUILayout.ColorField("Bottom-Left", spec.BottomLeft);
                spec.BottomRight = EditorGUILayout.ColorField("Bottom-Right", spec.BottomRight);
            }
        }

        EditorGUILayout.EndVertical();
        return spec;
    }

    private ColorBlock DrawColorBlockFields(string title, ColorBlock cb)
    {
        EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);
        cb.normalColor = EditorGUILayout.ColorField("Normal", cb.normalColor);
        cb.highlightedColor = EditorGUILayout.ColorField("Highlighted", cb.highlightedColor);
        cb.pressedColor = EditorGUILayout.ColorField("Pressed", cb.pressedColor);
        cb.selectedColor = EditorGUILayout.ColorField("Selected", cb.selectedColor);
        cb.disabledColor = EditorGUILayout.ColorField("Disabled", cb.disabledColor);
        return cb;
    }

    private void DrawGroupBox(
        PropertyCategory category,
        Action drawDefaults,
        Action<PropertyGroupEntry> drawGroupValueField)
    {
        if (!_categoryGroups.TryGetValue(category, out List<PropertyGroupEntry> groups))
        {
            return;
        }

        EditorGUILayout.BeginVertical("box");
        EditorGUI.indentLevel++;

        drawDefaults?.Invoke();

        if (groups.Count > 0)
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Push Default to All Groups", EditorStyles.miniButton))
            {
                foreach (PropertyGroupEntry g in groups)
                {
                    CopyDefaultToGroup(category, g);
                }
            }
            if (GUILayout.Button("Reset All to Original", EditorStyles.miniButton))
            {
                foreach (PropertyGroupEntry g in groups)
                {
                    ResetGroupToOriginal(category, g);
                }
            }
            if (GUILayout.Button("Enable All", EditorStyles.miniButton))
            {
                foreach (PropertyGroupEntry g in groups) g.Enabled = true;
            }
            if (GUILayout.Button("Disable All", EditorStyles.miniButton))
            {
                foreach (PropertyGroupEntry g in groups) g.Enabled = false;
            }
            EditorGUILayout.EndHorizontal();
        }

        EditorGUILayout.Space(4);

        if (groups.Count == 0)
        {
            EditorGUILayout.LabelField("No matching elements found under Root Object.", EditorStyles.miniLabel);
        }
        else
        {
            foreach (PropertyGroupEntry group in groups)
            {
                EditorGUILayout.BeginVertical("helpbox");

                // Header row: active toggle + group title + count + Reset button
                EditorGUILayout.BeginHorizontal();
                group.Enabled = EditorGUILayout.Toggle(group.Enabled, GUILayout.Width(18));
                EditorGUILayout.LabelField($"{group.Label}  ({group.Objects.Count})", EditorStyles.boldLabel);
                if (GUILayout.Button("Reset", EditorStyles.miniButton, GUILayout.Width(48)))
                {
                    ResetGroupToOriginal(category, group);
                }
                EditorGUILayout.EndHorizontal();

                // Readout of the element's actual existing value
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField($"Current: {group.CurrentSummary}", EditorStyles.miniLabel);
                if (category == PropertyCategory.TextColor ||
                    category == PropertyCategory.ImageColor ||
                    category == PropertyCategory.ButtonColors)
                {
                    EditorGUILayout.ColorField(GUIContent.none, group.OriginalColor, false, true, false, GUILayout.Width(54), GUILayout.Height(16));
                }
                EditorGUILayout.EndHorizontal();

                // Editable field for this specific group
                EditorGUI.BeginDisabledGroup(!group.Enabled);
                drawGroupValueField?.Invoke(group);
                EditorGUI.EndDisabledGroup();

                // Foldout arrow hiding the matching elements inside this group
                group.Foldout = EditorGUILayout.Foldout(group.Foldout, $"Matching Elements ({group.Objects.Count})", true);
                if (group.Foldout)
                {
                    EditorGUI.indentLevel++;
                    foreach (GameObject go in group.Objects)
                    {
                        if (go == null) continue;
                        EditorGUILayout.ObjectField(go, typeof(GameObject), true);
                    }
                    EditorGUI.indentLevel--;
                }

                EditorGUILayout.EndVertical();
            }
        }

        EditorGUI.indentLevel--;
        EditorGUILayout.EndVertical();
    }

    private void DrawApplyBar()
    {
        int totalEnabledObjects = 0;
        int activeCategories = 0;

        foreach (PropertyCategory cat in Enum.GetValues(typeof(PropertyCategory)))
        {
            if (!IsCategoryActive(cat)) continue;
            activeCategories++;
            if (_categoryGroups.TryGetValue(cat, out List<PropertyGroupEntry> list))
            {
                totalEnabledObjects += list.Where(g => g.Enabled).Sum(g => g.Objects.Count);
            }
        }

        GUI.enabled = activeCategories > 0 && totalEnabledObjects > 0;
        if (GUILayout.Button($"Apply Changes ({totalEnabledObjects} element updates across {activeCategories} option(s))", GUILayout.Height(36)))
        {
            ApplyAllActiveChanges();
            RebuildAllGroups();
        }
        GUI.enabled = true;
    }

    private bool IsCategoryActive(PropertyCategory cat)
    {
        switch (cat)
        {
            case PropertyCategory.Font: return applyFont;
            case PropertyCategory.FontSize: return applyFontSize;
            case PropertyCategory.TextColor: return applyTextColor;
            case PropertyCategory.FontStyle: return applyFontStyle;
            case PropertyCategory.Alignment: return applyAlignment;
            case PropertyCategory.LineSpacing: return applyLineSpacing;
            case PropertyCategory.ImageColor: return applyImageColor;
            case PropertyCategory.ImageSprite: return applyImageSprite;
            case PropertyCategory.RoundedSprite: return generateRoundedSprite;
            case PropertyCategory.ButtonColors: return applyButtonColors;
            default: return false;
        }
    }

    private void EnsureGroupsBuilt(PropertyCategory cat)
    {
        if (rootObject == null) return;
        RebuildCategory(cat);
    }

    private void RebuildAllGroups()
    {
        _categoryGroups.Clear();
        if (rootObject == null) return;

        foreach (PropertyCategory cat in Enum.GetValues(typeof(PropertyCategory)))
        {
            RebuildCategory(cat);
        }
    }

    private void RebuildCategory(PropertyCategory cat)
    {
        if (rootObject == null)
        {
            _categoryGroups[cat] = new List<PropertyGroupEntry>();
            return;
        }

        Transform[] allTransforms = rootObject.GetComponentsInChildren<Transform>(true);
        Dictionary<string, PropertyGroupEntry> map = new Dictionary<string, PropertyGroupEntry>();
        bool seededDefaults = false;

        foreach (Transform t in allTransforms)
        {
            GameObject go = t.gameObject;
            if (!MatchesElementFilter(go)) continue;
            if (!TryExtractProperty(go, cat, out string key, out string label, out PropertyGroupEntry seed))
            {
                continue;
            }

            if (!seededDefaults)
            {
                SeedDefaultFromFirstMatch(cat, seed);
                seededDefaults = true;
            }

            if (!map.TryGetValue(key, out PropertyGroupEntry entry))
            {
                entry = seed;
                entry.Key = key;
                entry.Label = label;
                entry.Foldout = false;
                entry.Enabled = true;
                ResetGroupToOriginal(cat, entry);
                map[key] = entry;
            }

            entry.Objects.Add(go);
        }

        List<PropertyGroupEntry> list = map.Values.ToList();
        if (cat == PropertyCategory.FontSize)
        {
            list.Sort((a, b) => a.OriginalFloat.CompareTo(b.OriginalFloat));
        }
        else
        {
            list.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        }

        _categoryGroups[cat] = list;
    }

    private void SeedDefaultFromFirstMatch(PropertyCategory cat, PropertyGroupEntry first)
    {
        switch (cat)
        {
            case PropertyCategory.Font:
                defaultTmpFont = first.OriginalTmpFont;
                defaultLegacyFont = first.OriginalLegacyFont;
                break;
            case PropertyCategory.FontSize:
                defaultFontSize = first.OriginalFloat;
                break;
            case PropertyCategory.TextColor:
                defaultTextGradient = GradientSpec.FromSolid(first.OriginalColor);
                break;
            case PropertyCategory.FontStyle:
                defaultTmpStyle = first.OriginalTmpStyle;
                defaultLegacyStyle = first.OriginalLegacyStyle;
                break;
            case PropertyCategory.Alignment:
                defaultTmpAlignment = first.OriginalTmpAlignment;
                defaultLegacyAlignment = first.OriginalLegacyAlignment;
                break;
            case PropertyCategory.LineSpacing:
                defaultLineSpacing = first.OriginalFloat;
                break;
            case PropertyCategory.ImageColor:
                defaultImageGradient = GradientSpec.FromSolid(first.OriginalColor);
                break;
            case PropertyCategory.ImageSprite:
                defaultSprite = first.OriginalSprite;
                break;
            case PropertyCategory.RoundedSprite:
                defaultSprite = first.OriginalSprite;
                break;
            case PropertyCategory.ButtonColors:
                defaultButtonColors = first.OriginalButtonColors;
                defaultButtonNormalGradient = GradientSpec.FromSolid(first.OriginalButtonColors.normalColor);
                break;
        }
    }

    private void ResetGroupToOriginal(PropertyCategory cat, PropertyGroupEntry entry)
    {
        switch (cat)
        {
            case PropertyCategory.Font:
                entry.TmpFontValue = entry.OriginalTmpFont;
                entry.LegacyFontValue = entry.OriginalLegacyFont;
                break;
            case PropertyCategory.FontSize:
            case PropertyCategory.LineSpacing:
                entry.FloatValue = entry.OriginalFloat;
                break;
            case PropertyCategory.TextColor:
            case PropertyCategory.ImageColor:
                entry.GradientValue = GradientSpec.FromSolid(entry.OriginalColor);
                break;
            case PropertyCategory.FontStyle:
                entry.TmpStyleValue = entry.OriginalTmpStyle;
                entry.LegacyStyleValue = entry.OriginalLegacyStyle;
                break;
            case PropertyCategory.Alignment:
                entry.TmpAlignmentValue = entry.OriginalTmpAlignment;
                entry.LegacyAlignmentValue = entry.OriginalLegacyAlignment;
                break;
            case PropertyCategory.ImageSprite:
                entry.SpriteValue = entry.OriginalSprite;
                break;
            case PropertyCategory.RoundedSprite:
                entry.CornerRadiusValue = defaultCornerRadiusPx;
                break;
            case PropertyCategory.ButtonColors:
                entry.ButtonColorsValue = entry.OriginalButtonColors;
                entry.ButtonNormalGradient = GradientSpec.FromSolid(entry.OriginalButtonColors.normalColor);
                break;
        }
    }

    private void CopyDefaultToGroup(PropertyCategory cat, PropertyGroupEntry entry)
    {
        switch (cat)
        {
            case PropertyCategory.Font:
                entry.TmpFontValue = defaultTmpFont;
                entry.LegacyFontValue = defaultLegacyFont;
                break;
            case PropertyCategory.FontSize:
                entry.FloatValue = defaultFontSize;
                break;
            case PropertyCategory.TextColor:
                entry.GradientValue = defaultTextGradient;
                break;
            case PropertyCategory.FontStyle:
                entry.TmpStyleValue = defaultTmpStyle;
                entry.LegacyStyleValue = defaultLegacyStyle;
                break;
            case PropertyCategory.Alignment:
                entry.TmpAlignmentValue = defaultTmpAlignment;
                entry.LegacyAlignmentValue = defaultLegacyAlignment;
                break;
            case PropertyCategory.LineSpacing:
                entry.FloatValue = defaultLineSpacing;
                break;
            case PropertyCategory.ImageColor:
                entry.GradientValue = defaultImageGradient;
                break;
            case PropertyCategory.ImageSprite:
                entry.SpriteValue = defaultSprite;
                break;
            case PropertyCategory.RoundedSprite:
                entry.CornerRadiusValue = defaultCornerRadiusPx;
                break;
            case PropertyCategory.ButtonColors:
                entry.ButtonColorsValue = defaultButtonColors;
                entry.ButtonNormalGradient = defaultButtonNormalGradient;
                break;
        }
    }

    private bool MatchesElementFilter(GameObject go)
    {
        bool hasButton = go.GetComponent<Button>() != null;
        bool hasText = go.GetComponent<TMP_Text>() != null || go.GetComponent<Text>() != null;
        bool hasImage = go.GetComponent<Image>() != null;

        switch (elementFilter)
        {
            case ElementFilter.Buttons:
                return hasButton;
            case ElementFilter.TextOnly:
                return hasText;
            case ElementFilter.ImagesAndBackgrounds:
                return hasImage && !hasButton;
            default:
                return hasButton || hasText || hasImage;
        }
    }

    private bool TryExtractProperty(
        GameObject go,
        PropertyCategory cat,
        out string key,
        out string label,
        out PropertyGroupEntry seed)
    {
        key = null;
        label = null;
        seed = new PropertyGroupEntry();

        TMP_Text tmp = go.GetComponent<TMP_Text>();
        Text leg = go.GetComponent<Text>();
        Image img = go.GetComponent<Image>();
        Button btn = go.GetComponent<Button>();

        switch (cat)
        {
            case PropertyCategory.Font:
                if (tmp != null)
                {
                    string n = tmp.font != null ? tmp.font.name : "None";
                    key = "TMP:" + n;
                    label = $"TMP Font: {n}";
                    seed.CurrentSummary = $"TMP Font \"{n}\"";
                    seed.OriginalTmpFont = tmp.font;
                    return true;
                }
                if (leg != null)
                {
                    string n = leg.font != null ? leg.font.name : "None";
                    key = "LEG:" + n;
                    label = $"Legacy Font: {n}";
                    seed.CurrentSummary = $"Legacy Font \"{n}\"";
                    seed.OriginalLegacyFont = leg.font;
                    return true;
                }
                return false;

            case PropertyCategory.FontSize:
                if (tmp != null)
                {
                    float rounded = Mathf.Round(tmp.fontSize * 100f) / 100f;
                    key = "TMP_SIZE:" + rounded.ToString("0.##");
                    label = $"Size {rounded:0.##} (TMP)";
                    seed.CurrentSummary = $"{rounded:0.##} pt (TextMeshPro)";
                    seed.OriginalFloat = rounded;
                    return true;
                }
                if (leg != null)
                {
                    key = "LEG_SIZE:" + leg.fontSize;
                    label = $"Size {leg.fontSize} (Legacy)";
                    seed.CurrentSummary = $"{leg.fontSize} pt (Legacy Text)";
                    seed.OriginalFloat = leg.fontSize;
                    return true;
                }
                return false;

            case PropertyCategory.TextColor:
                if (tmp != null)
                {
                    Color c = tmp.enableVertexGradient ? tmp.colorGradient.topLeft : tmp.color;
                    string hex = "#" + ColorUtility.ToHtmlStringRGBA(c);
                    key = "TXT_COL:" + hex;
                    label = $"Text Color {hex}";
                    seed.CurrentSummary = tmp.enableVertexGradient ? $"Gradient (Top-Left {hex}, TMP)" : $"{hex} (TMP)";
                    seed.OriginalColor = c;
                    return true;
                }
                if (leg != null)
                {
                    string hex = "#" + ColorUtility.ToHtmlStringRGBA(leg.color);
                    key = "TXT_COL:" + hex;
                    label = $"Text Color {hex}";
                    seed.CurrentSummary = $"{hex} (Legacy)";
                    seed.OriginalColor = leg.color;
                    return true;
                }
                return false;

            case PropertyCategory.FontStyle:
                if (tmp != null)
                {
                    key = "TMP_STYLE:" + tmp.fontStyle;
                    label = $"Style: {tmp.fontStyle} (TMP)";
                    seed.CurrentSummary = $"{tmp.fontStyle} (TMP)";
                    seed.OriginalTmpStyle = tmp.fontStyle;
                    return true;
                }
                if (leg != null)
                {
                    key = "LEG_STYLE:" + leg.fontStyle;
                    label = $"Style: {leg.fontStyle} (Legacy)";
                    seed.CurrentSummary = $"{leg.fontStyle} (Legacy)";
                    seed.OriginalLegacyStyle = leg.fontStyle;
                    return true;
                }
                return false;

            case PropertyCategory.Alignment:
                if (tmp != null)
                {
                    key = "TMP_ALIGN:" + tmp.alignment;
                    label = $"Alignment: {tmp.alignment}";
                    seed.CurrentSummary = $"{tmp.alignment} (TMP)";
                    seed.OriginalTmpAlignment = tmp.alignment;
                    return true;
                }
                if (leg != null)
                {
                    key = "LEG_ALIGN:" + leg.alignment;
                    label = $"Alignment: {leg.alignment}";
                    seed.CurrentSummary = $"{leg.alignment} (Legacy)";
                    seed.OriginalLegacyAlignment = leg.alignment;
                    return true;
                }
                return false;

            case PropertyCategory.LineSpacing:
                if (tmp != null)
                {
                    float s = Mathf.Round(tmp.lineSpacing * 100f) / 100f;
                    key = "TMP_SPACE:" + s.ToString("0.##");
                    label = $"Line Spacing: {s:0.##}";
                    seed.CurrentSummary = $"{s:0.##} (TMP)";
                    seed.OriginalFloat = s;
                    return true;
                }
                if (leg != null)
                {
                    float s = Mathf.Round(leg.lineSpacing * 100f) / 100f;
                    key = "LEG_SPACE:" + s.ToString("0.##");
                    label = $"Line Spacing: {s:0.##}";
                    seed.CurrentSummary = $"{s:0.##} (Legacy)";
                    seed.OriginalFloat = s;
                    return true;
                }
                return false;

            case PropertyCategory.ImageColor:
                if (img != null)
                {
                    string hex = "#" + ColorUtility.ToHtmlStringRGBA(img.color);
                    key = "IMG_COL:" + hex;
                    label = $"Image Color {hex}";
                    seed.CurrentSummary = $"{hex}";
                    seed.OriginalColor = img.color;
                    return true;
                }
                return false;

            case PropertyCategory.ImageSprite:
                if (img != null)
                {
                    string n = img.sprite != null ? img.sprite.name : "None";
                    key = "SPR:" + n;
                    label = $"Sprite: {n}";
                    seed.CurrentSummary = $"Sprite \"{n}\" ({img.type})";
                    seed.OriginalSprite = img.sprite;
                    return true;
                }
                return false;

            case PropertyCategory.RoundedSprite:
                if (img != null)
                {
                    string n = img.sprite != null ? img.sprite.name : "None";
                    key = "ROUND_SPR:" + n;
                    label = $"Sprite: {n}";
                    seed.CurrentSummary = $"Sprite \"{n}\" ({img.type})";
                    seed.OriginalSprite = img.sprite;
                    seed.CornerRadiusValue = defaultCornerRadiusPx;
                    return true;
                }
                return false;

            case PropertyCategory.ButtonColors:
                if (btn != null)
                {
                    ColorBlock cb = btn.colors;
                    string hex = "#" + ColorUtility.ToHtmlStringRGBA(cb.normalColor);
                    key = "BTN_COL:" + hex;
                    label = $"Button Normal {hex}";
                    seed.CurrentSummary = $"Normal {hex}, Highlight #{ColorUtility.ToHtmlStringRGBA(cb.highlightedColor)}";
                    seed.OriginalColor = cb.normalColor;
                    seed.OriginalButtonColors = cb;
                    return true;
                }
                return false;

            default:
                return false;
        }
    }

    private void ApplyAllActiveChanges()
    {
        foreach (PropertyCategory cat in Enum.GetValues(typeof(PropertyCategory)))
        {
            if (!IsCategoryActive(cat)) continue;
            if (!_categoryGroups.TryGetValue(cat, out List<PropertyGroupEntry> groups)) continue;

            foreach (PropertyGroupEntry group in groups)
            {
                if (!group.Enabled) continue;

                Sprite roundedSprite = null;
                if (cat == PropertyCategory.RoundedSprite)
                {
                    roundedSprite = GetOrCreateRoundedSprite(
                        roundedTextureSize,
                        group.CornerRadiusValue,
                        roundedSpriteTint,
                        generatedSpriteFolder);
                }

                Sprite imageGradientSprite = null;
                if (cat == PropertyCategory.ImageColor && group.GradientValue.FillMode == ColorFillMode.Gradient)
                {
                    imageGradientSprite = GetOrCreateGradientSprite(group.GradientValue, generatedSpriteFolder);
                }

                Sprite buttonGradientSprite = null;
                if (cat == PropertyCategory.ButtonColors && group.ButtonNormalGradient.FillMode == ColorFillMode.Gradient)
                {
                    buttonGradientSprite = GetOrCreateGradientSprite(group.ButtonNormalGradient, generatedSpriteFolder);
                }

                foreach (GameObject go in group.Objects)
                {
                    if (go == null) continue;
                    ApplyCategoryToObject(go, cat, group, roundedSprite, imageGradientSprite, buttonGradientSprite);
                }
            }
        }
    }

    private void ApplyCategoryToObject(
        GameObject go,
        PropertyCategory cat,
        PropertyGroupEntry group,
        Sprite roundedSprite,
        Sprite imageGradientSprite,
        Sprite buttonGradientSprite)
    {
        TMP_Text tmp = go.GetComponent<TMP_Text>();
        Text leg = go.GetComponent<Text>();
        Image img = go.GetComponent<Image>();
        Button btn = go.GetComponent<Button>();

        switch (cat)
        {
            case PropertyCategory.Font:
                if (tmp != null && group.TmpFontValue != null)
                {
                    Undo.RecordObject(tmp, "Change TMP Font");
                    tmp.font = group.TmpFontValue;
                    EditorUtility.SetDirty(tmp);
                }
                if (leg != null && group.LegacyFontValue != null)
                {
                    Undo.RecordObject(leg, "Change Legacy Font");
                    leg.font = group.LegacyFontValue;
                    EditorUtility.SetDirty(leg);
                }
                break;

            case PropertyCategory.FontSize:
                if (tmp != null)
                {
                    Undo.RecordObject(tmp, "Change TMP Font Size");
                    tmp.fontSize = group.FloatValue;
                    EditorUtility.SetDirty(tmp);
                }
                if (leg != null)
                {
                    Undo.RecordObject(leg, "Change Legacy Font Size");
                    leg.fontSize = Mathf.RoundToInt(group.FloatValue);
                    EditorUtility.SetDirty(leg);
                }
                break;

            case PropertyCategory.TextColor:
                if (tmp != null)
                {
                    Undo.RecordObject(tmp, "Change TMP Text Color/Gradient");
                    if (group.GradientValue.FillMode == ColorFillMode.Gradient)
                    {
                        tmp.color = Color.white;
                        tmp.enableVertexGradient = true;
                        tmp.colorGradient = group.GradientValue.ToVertexGradient();
                    }
                    else
                    {
                        tmp.enableVertexGradient = false;
                        tmp.color = group.GradientValue.SolidColor;
                    }
                    EditorUtility.SetDirty(tmp);
                }
                if (leg != null)
                {
                    Undo.RecordObject(leg, "Change Legacy Text Color");
                    leg.color = group.GradientValue.FillMode == ColorFillMode.Gradient
                        ? group.GradientValue.StartColor
                        : group.GradientValue.SolidColor;
                    EditorUtility.SetDirty(leg);
                }
                break;

            case PropertyCategory.FontStyle:
                if (tmp != null)
                {
                    Undo.RecordObject(tmp, "Change TMP Font Style");
                    tmp.fontStyle = group.TmpStyleValue;
                    EditorUtility.SetDirty(tmp);
                }
                if (leg != null)
                {
                    Undo.RecordObject(leg, "Change Legacy Font Style");
                    leg.fontStyle = group.LegacyStyleValue;
                    EditorUtility.SetDirty(leg);
                }
                break;

            case PropertyCategory.Alignment:
                if (tmp != null)
                {
                    Undo.RecordObject(tmp, "Change TMP Alignment");
                    tmp.alignment = group.TmpAlignmentValue;
                    EditorUtility.SetDirty(tmp);
                }
                if (leg != null)
                {
                    Undo.RecordObject(leg, "Change Legacy Alignment");
                    leg.alignment = group.LegacyAlignmentValue;
                    EditorUtility.SetDirty(leg);
                }
                break;

            case PropertyCategory.LineSpacing:
                if (tmp != null)
                {
                    Undo.RecordObject(tmp, "Change TMP Line Spacing");
                    tmp.lineSpacing = group.FloatValue;
                    EditorUtility.SetDirty(tmp);
                }
                if (leg != null)
                {
                    Undo.RecordObject(leg, "Change Legacy Line Spacing");
                    leg.lineSpacing = group.FloatValue;
                    EditorUtility.SetDirty(leg);
                }
                break;

            case PropertyCategory.ImageColor:
                if (img != null)
                {
                    Undo.RecordObject(img, "Change Image Color/Gradient");
                    if (group.GradientValue.FillMode == ColorFillMode.Gradient && imageGradientSprite != null)
                    {
                        img.sprite = imageGradientSprite;
                        img.type = Image.Type.Sliced;
                        img.color = Color.white;
                    }
                    else
                    {
                        img.color = group.GradientValue.SolidColor;
                    }
                    EditorUtility.SetDirty(img);
                }
                break;

            case PropertyCategory.ImageSprite:
                if (img != null && group.SpriteValue != null)
                {
                    Undo.RecordObject(img, "Change Image Sprite");
                    img.sprite = group.SpriteValue;
                    EditorUtility.SetDirty(img);
                }
                break;

            case PropertyCategory.RoundedSprite:
                if (img != null && roundedSprite != null)
                {
                    Undo.RecordObject(img, "Apply Rounded Corner Sprite");
                    img.sprite = roundedSprite;
                    img.type = Image.Type.Sliced;
                    EditorUtility.SetDirty(img);
                }
                break;

            case PropertyCategory.ButtonColors:
                if (btn != null)
                {
                    Undo.RecordObject(btn, "Change Button Colors/Gradient");
                    if (group.ButtonNormalGradient.FillMode == ColorFillMode.Gradient && buttonGradientSprite != null)
                    {
                        Image targetImg = btn.targetGraphic as Image ?? go.GetComponent<Image>();
                        if (targetImg != null)
                        {
                            Undo.RecordObject(targetImg, "Apply Button Gradient Sprite");
                            targetImg.sprite = buttonGradientSprite;
                            targetImg.type = Image.Type.Sliced;
                            targetImg.color = Color.white;
                            EditorUtility.SetDirty(targetImg);
                        }
                        ColorBlock cb = group.ButtonColorsValue;
                        cb.normalColor = Color.white;
                        btn.colors = cb;
                    }
                    else
                    {
                        btn.colors = group.ButtonColorsValue;
                    }
                    EditorUtility.SetDirty(btn);
                }
                break;
        }
    }

    private static void EnsureFolderExists(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        string[] parts = folder.Split('/');
        string current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next))
            {
                AssetDatabase.CreateFolder(current, parts[i]);
            }
            current = next;
        }
    }

    private static Sprite GetOrCreateGradientSprite(GradientSpec spec, string folder)
    {
        EnsureFolderExists(folder);

        const int size = 128;
        string safeSig = spec.BuildSignature().Replace("#", "");
        string fileName = $"Grad_{safeSig}.png";
        string assetPath = Path.Combine(folder, fileName).Replace("\\", "/");

        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        for (int y = 0; y < size; y++)
        {
            float v = size > 1 ? (float)y / (size - 1) : 0f;
            for (int x = 0; x < size; x++)
            {
                float u = size > 1 ? (float)x / (size - 1) : 0f;
                tex.SetPixel(x, y, spec.SampleColor(u, v));
            }
        }

        tex.Apply();
        File.WriteAllBytes(assetPath, tex.EncodeToPNG());
        DestroyImmediate(tex);

        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

        TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.filterMode = FilterMode.Bilinear;
            int border = size / 4;
            importer.spriteBorder = new Vector4(border, border, border, border);
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
    }

    private static Sprite GetOrCreateRoundedSprite(int size, int radius, Color tint, string folder)
    {
        EnsureFolderExists(folder);

        string fileName = $"Rounded_{size}_R{radius}.png";
        string assetPath = Path.Combine(folder, fileName).Replace("\\", "/");

        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        float r = Mathf.Clamp(radius, 1, size / 2 - 1);
        float innerMin = r;
        float innerMax = size - 1 - r;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float cx = Mathf.Clamp(x, innerMin, innerMax);
                float cy = Mathf.Clamp(y, innerMin, innerMax);
                float dist = Vector2.Distance(new Vector2(x, y), new Vector2(cx, cy));
                float alpha = dist <= r ? 1f : Mathf.Clamp01(1f - (dist - r));

                Color c = tint;
                c.a *= alpha;
                tex.SetPixel(x, y, c);
            }
        }

        tex.Apply();
        File.WriteAllBytes(assetPath, tex.EncodeToPNG());
        DestroyImmediate(tex);

        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

        TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.filterMode = FilterMode.Bilinear;
            int border = Mathf.Clamp(radius + 1, 1, size / 2 - 1);
            importer.spriteBorder = new Vector4(border, border, border, border);
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
    }
}
#endif