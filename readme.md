# GUI Style Batch Editor

A Unity Editor window (`Assets/Editor/GuiStyleBatchEditor.cs`) for batch-editing UI hierarchies under a target root object, with optional real-time live editing, session snapshots, and rounded 9-slice sprite generation.

---

## Features

* **Hierarchy Scanning & Filtering:** Scans children under a selected **Root Object** and filters elements by **All**, **Buttons**, **TextOnly**, or **ImagesAndBackgrounds**.
* **Property Grouping:** Groups matching elements by detected property value so you can adjust or toggle individual groups, push defaults across groups, or reset to original values.
* **Text Formatting:**
  * **Font:** Update TextMeshPro (`TMP_Text` / `TMP_FontAsset`) and Legacy UI (`Text` / `Font`) fonts.
  * **Font Size:** Batch-adjust font sizes across grouped elements.
  * **Text Color:** Update text colors with optional **Keep Base Color** support.
  * **Font Style:** Batch-set TextMeshPro `FontStyles` and Legacy `FontStyle`.
  * **Alignment:** Batch-set TextMeshPro `TextAlignmentOptions` and Legacy `TextAnchor`.
  * **Line Spacing:** Batch-adjust line spacing on text components.
* **Backgrounds, Rounded Corners & Buttons:**
  * **Image Color:** Batch-update `Image` colors with optional **Keep Base Color** support.
  * **Image Sprite:** Swap `Image` sprites across grouped elements.
  * **Rounded Corners (9-Slice):** Generate rounded-corner sprites (`Texture2D` / `Sprite`) with configurable texture size, corner radius, tint/base-color preservation, and save folder (`Assets/GeneratedUISprites` by default).
  * **Button Colors:** Batch-update `Button` `ColorBlock` states (`normalColor`, `highlightedColor`, `pressedColor`, `selectedColor`, `disabledColor`).
* **Real-Time Live Editing & Session Snapshots:**
  * Captures a pre-edit snapshot of affected components during live sessions.
  * Supports **Revert Live Session** to restore captured component states and **Clear Snapshot** when done.

---

## Installation

1. Place `GuiStyleBatchEditor.cs` inside `Assets/Editor/` (for example, `Assets/Editor/GuiStyleBatchEditor.cs`).
2. Wait for Unity to compile the Editor script.

---

## Usage

1. Open the window from the Unity top menu: **`Tools > VRChat UI > GUI Style Batch Editor`**.
2. Assign a **Root Object** (or click **Use Selected GameObject**), then choose an **Element Filter**.
3. Toggle **Real-Time Live Editing** on or off as desired.
4. Enable one or more formatting options under **Text Formatting** or **Backgrounds, Rounded Corners & Buttons**, configure group or default values, and click **Apply Changes** (or **Bake & Save PNG Assets** when live editing is active).
5. Use **Revert Live Session** if you want to roll back live changes back to the captured session snapshot.

---

## Notes

* This tool runs strictly inside the Unity Editor (`#if UNITY_EDITOR`) and is intended for UI authoring and cleanup workflows.
* Keep a scene or prefab backup or use Unity's Undo / snapshot controls before applying large batch changes.

## License

MIT License

Copyright (c) 2026 kershvrc

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.