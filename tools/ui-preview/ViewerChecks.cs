using System;
using Preview = ElementNoteMod.Main;
using Element.Presentation.Overlay.Covers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Element.Application.Mods;
using Element.Application.Settings;
using ElementUI.Ugui;
using Element.Configuration;
using Element.Configuration.Overlay;
using Element.Domain.Layout;
using Element.Infrastructure.Mods;
using Element.Presentation.OverlayEditor;
using Element.Presentation.OverlayEditor.Kinds;
using Element.Presentation.OverlayEditor.ModEditor;
using Element.Presentation.Overlay.Canvas;
using Element.Presentation.Overlay.Fonts;
using Element.Presentation.Overlay.Mods;
using Element.Presentation.Ui.Popovers;
using Element.Presentation.Ui.Theme;
using Element.Presentation.Ui.Widgets;
using Element.Infrastructure.Storage;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Element.Editor
{
  public static partial class SettingsPreview
  {
    public static void RenderViewer()
    {
      _output = Environment.GetEnvironmentVariable("VIEWER_OUT");
      _fonts = Path.Combine(_output, "Fonts");
      Directory.CreateDirectory(_fonts);
      CheckViewerPreload();
      RenderViewerLayout(Screen.width, Screen.height, SystemLanguage.Korean, "viewer-ko");
      RenderViewerLayout(Screen.width, Screen.height, SystemLanguage.English, "viewer-en");
      Debug.Log("VIEWER_PREVIEW_OK " + _checks);
    }

    // ElementNoteMod loads after Element. Its page loads while the overlay is
    // still hidden, so the first play only shows it, and the ones after too.
    private static void CheckViewerPreload()
    {
      TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Font/MAPLESTORY_OTF_BOLD SDF.asset");
      PreviewModAssemblies mods = new PreviewModAssemblies();
      List<string> warnings = new List<string>();
      var host = new OverlayCanvasHost { ModElements = new ModElements(mods, warnings.Add) };
      host.SetFonts(new OverlayFonts(font, font.material, null, null));
      host.ConfigureLayouts(new List<OverlayLayoutSettings>
      {
        new OverlayLayoutSettings
        {
          Id = OverlayElementIds.New(OverlayElementIds.ModPrefix),
          TemplateId = "ElementNoteMod/viewer",
          Customized = true,
          Scale = 1,
          LayoutVersion = 1,
          Anchor = Anchor9.BottomLeft,
          OffsetX = 30,
          OffsetY = 30,
          Mod = new OverlayModSettings { Data = "{\"Limb\":0}" },
        },
      });
      var covers = new KeyViewerCovers(host);
      Action frame = () =>
      {
        host.TickHidden();
        covers.Tick();
        Preview.Tick();
      };
      Preview.Connect();
      int loads = Preview.Loads;
      frame();
      Assert(Preview.Loads == loads, "Nothing loads before ElementNoteMod is there");
      mods.Add(new ModAssembly("ElementNoteMod", typeof(ElementNoteMod.Viewer.ViewerElement).Assembly, () => true));
      frame();
      Assert(Preview.Loads == loads + 1 && Preview.Pages.Count == 0 && !host.Root.activeSelf,
        "The page loads before the first play, hidden: " + (Preview.Loads - loads) + " " + string.Join(" | ", warnings));
      for (int play = 1; play <= 2; play++)
      {
        host.SetVisible(true);
        covers.Tick();
        Assert(Preview.Loads == loads + 1 && Preview.Pages.Count == 1, "Play " + play + " only shows it");
        Assert(Preview.Pages.Single().Value.Equals(host.LayoutTargets.Single().Bounds), "where the element is");
        host.SetVisible(false);
        Assert(Preview.Pages.Count == 0, "and its end only hides it");
      }
      Preview.Close();
      Object.DestroyImmediate(host.Root);
    }

    private static void RenderViewerLayout(int width, int height, SystemLanguage language, string name)
    {
      RDString.language = language;
      TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Font/MAPLESTORY_OTF_BOLD SDF.asset");
      int screenWidth = Screen.width,
        screenHeight = Screen.height;
      var settings = new ElementSettings { ReduceUiMotion = true };
      SettingsMigrator.Migrate(settings);
      UiTheme.SetHighlight(settings.HighlightColor);
      var host = new OverlayCanvasHost();
      var catalog = new OverlayFontCatalog(_fonts, new PreviewFontPicker(VerdanaFile), Debug.LogWarning,
        (action, exception) => Debug.LogException(exception));
      host.SetFonts(new OverlayFonts(font, font.material, catalog, catalog));
      host.ConfigureLayouts(settings.OverlayLayouts);
      var editor = new OverlayEditorScreen(host, font, _ => { }, settings);
      var eventsRoot = new GameObject("Fixture events", typeof(EventSystem));
      // Batch edit mode does not run EventSystem's play-mode lifecycle.
      Call(eventsRoot.GetComponent<EventSystem>(), "OnEnable");
      editor.Open();
      GameObject root = Session(editor).Root;
      root.SetActive(true);
      var cameraRoot = new GameObject("Layout preview camera", typeof(Camera));
      Camera camera = cameraRoot.GetComponent<Camera>();
      camera.orthographic = true;
      camera.clearFlags = CameraClearFlags.SolidColor;
      camera.backgroundColor = new Color(.04f, .05f, .07f);
      var texture = new RenderTexture(screenWidth, screenHeight, 24);
      camera.targetTexture = texture;
      var canvases = new[] { host.Root.GetComponent<Canvas>(), root.GetComponent<Canvas>() };
      _refresh = () =>
      {
        Call(editor, "UpdateFrames");
        Settle();
      };
      editor.Resize(width, height);
      Canvas.ForceUpdateCanvases();

      PreviewModAssemblies mods = new PreviewModAssemblies();
      List<string> warnings = new List<string>();
      mods.Add(new ModAssembly("ElementNoteMod", typeof(ElementNoteMod.Viewer.ViewerElement).Assembly, () => true));
      host.ModElements = new ModElements(mods, warnings.Add);
      Preview.Connect();
      var covers = new KeyViewerCovers(host);
      for (int i = 0; i < 2; i++)
      {
        Call(editor, "ToggleAddMenu");
        Settle();
        Press(Rows(AddMenu(editor)).Single(row => row.name == "Add Extension"));
        RectTransform list = Field<ListMenu>(Kind<ModKind>(editor), "_menu").Root;
        Assert(warnings.Count == 0, string.Join(" | ", warnings));
        int added = Session(editor).History.Version;
        Press(Rows(list).Single(row => row.name == "Add ElementNoteMod/viewer"));
        Settle();
        Assert(Kind<ModKind>(editor).Editor?.IsOpen != true && Session(editor).History.Version == added + 1,
          "The viewer has no editing screen: it is placed at once, one undo step");
        var element = host.LayoutTargets.OfType<ModOverlayElement>().Last();
        Select(editor, IndexOf(editor, element));
        Settle();
        var bar = ElementBar(editor);
        Assert(bar.Visible && SegmentShown(bar.Root) == 0, "Hand is selected");
        Assert(ByName<Pressable>(bar.Root, "Edit mod element") == null && ByName<Pressable>(bar.Root, "Grow from") != null
          && ByName<RectTransform>(bar.Root, "Drag element toolbar") != null,
          "The toolbar has its grip and Grow from, and no Edit element");
        Assert(!Kind<ModKind>(editor).Edit(element), "Edit, a double-click and Enter open nothing");
        if (i == 1)
        {
          int version = Session(editor).History.Version;
          ClickOption(bar.Root, L("발", "Foot"));
          Settle();
          Assert(element.Settings.Mod.Data.Contains("\"Limb\":1") && Session(editor).History.Version == version + 1,
            "Switch to foot in one undo step");
        }
        host.Surfaces.SetPanels(editor.NativeExclusions);
        covers.Tick();
        Preview.Tick();
        // Batch mode renders the same Unity frame throughout the test.
        element.HideSurface();
        covers.Tick();
        Settle();
        covers.Tick();
        Assert(Preview.Pages.Count == i + 1 && Preview.Cuts > 0, "Each page leaves room for the toolbar");
        Assert(Preview.Pages.Single(p => p.Key.StartsWith(i == 0 ? "hand:" : "foot:")).Value.Equals(element.Bounds),
          "The selected page follows the element");
        Assert(element.Settings.Mod.Width == (i == 0 ? 400 : 200), "The frame fits the page " + element.Settings.Mod.Width);
        int calls = Preview.Calls;
        covers.Tick();
        Assert(calls == Preview.Calls, "No native changes on a quiet frame");
        SaveFrame(camera, texture, canvases, name + (i == 0 ? "-hand" : "-foot"));
      }
      Assert(host.LayoutTargets.OfType<ModOverlayElement>().Count() == 2, "Two viewers");

      // A viewer Element moved from its old ElementNote viewer: Element hands over
      // the old Scale, and out of the editor the viewer comes back at the size
      // players saw (two pixels per point here), kept in the layout once.
      var moved = host.LayoutTargets.OfType<ModOverlayElement>().First();
      moved.Settings.Mod.Data = "{\"Limb\":0,\"LegacyScale\":1.25}";
      moved.Settings.Scale = 1;
      moved.Apply();
      moved.UpdateSurface(new Rect(4, 4, 100, 100), true, new List<Rect>());
      Assert(moved.Settings.Scale == 1 && moved.Settings.Mod.Data.Contains("1.25"), "The layout editor leaves the old scale alone");
      host.SetVisible(true);
      host.SetLayoutPreview(false);
      moved.UpdateSurface(new Rect(5, 5, 100, 100), true, new List<Rect>());
      moved.UpdateSurface(new Rect(6, 6, 100, 100), true, new List<Rect>());
      float expected = 1.25f * 2 / Mathf.Sqrt(screenWidth / 1920f * (screenHeight / 1080f));
      Assert(Mathf.Abs(moved.Settings.Scale - expected) < .001f && moved.Settings.Mod.Data.Contains("\"LegacyScale\":0"),
        "A moved viewer keeps the size players saw: " + moved.Settings.Scale + " / " + expected + " " + moved.Settings.Mod.Data);
      moved.UpdateSurface(new Rect(7, 7, 100, 100), true, new List<Rect>());
      Assert(Mathf.Abs(moved.Settings.Scale - expected) < .001f, "It is worked out once");
      Preview.Close();
      _refresh = null;
      camera.targetTexture = null;
      texture.Release();
      Object.DestroyImmediate(cameraRoot);
      Object.DestroyImmediate(eventsRoot);
      editor.Dispose();
      host.Dispose();
    }
  }
}
