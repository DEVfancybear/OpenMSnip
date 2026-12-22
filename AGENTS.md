# OpenMSnip agent guide

A Windows port of MSnip (screenshots, drawing, pins, recording, text recognition, translation) in **C# 15 / .NET 11** on **AwAUI**, shipped as one **Native AOT** program.

| Folder | Contents |
| --- | --- |
| `src/OpenMSnip.Core` | Algorithms, settings and texts. No windows. |
| `src/OpenMSnip` | The application: windows, features, Windows API calls. Knows no desktop backend. |
| `src/OpenMSnip.Desktop` | The executable. Picks the AwAUI backend. |
| `tests/OpenMSnip.Tests` | A small test program. Window tests run on AwAUI's headless platform. |
| `scripts/package.ps1` | Builds what a release consists of. |

## Native AOT and trimming (mandatory)

`src/` stays free of `IL2026`, `IL3050` and `IL2070`–`IL2095`. The analyzers run in every build, and warnings are errors.

- No member discovery by reflection, `Activator.CreateInstance`, `Type.GetType`, `Expression.Compile`, `Reflection.Emit` or `dynamic`.
- JSON goes through `CoreJson` (a source-generated context), `JsonNode` or `Utf8JsonWriter`. No anonymous types, no overload without a `JsonTypeInfo`, no generic `JsonArray.Add<T>`.
- Windows API: `LibraryImport` with blittable types, COM through `[GeneratedComInterface]`.
- Never hide a warning with a pragma or a suppression attribute.
- Before finishing a larger change, publish the program and the tests natively and run them: `scripts/package.ps1`, and `dotnet publish tests/OpenMSnip.Tests -c Release -r win-x64`.

## C# 15

Follow [.agents/skills/csharp-15/SKILL.md](.agents/skills/csharp-15/SKILL.md) for new code:

- a `closed record` with `sealed` leaves, or a `union`, where a value is one of a few known shapes; then switch without a discard arm, so that a new case is noticed;
- `[with(capacity: n)]` and `[with(comparer)]` for collections; `SearchValues`, `FrozenSet` and `FrozenDictionary` for fixed tables; `stackalloc`, `ArrayPool` and spans in loops over pixels or characters;
- labeled `break` and `continue` instead of flags or `goto` in nested loops (`IDE0410`, checked in the build).

Memory matters, because the program sits next to the clock all day: free bitmaps early, do not keep full screens, and keep the collector settings in `OpenMSnip.Desktop.csproj`.

## Windows and texts

- Look at the running window, not only at the code. Use [.agents/skills/awaui-debug/SKILL.md](.agents/skills/awaui-debug/SKILL.md); start the program with `--allow-second --data <empty folder>`, so that a running copy and its settings stay untouched. Window tests also write pictures: `--out <folder>`.
- Every function has a visible button or menu item with a name. A shortcut alone is not enough.
- Texts are English in the code, inside `L.T("…")`, with a Vietnamese translation in `src/OpenMSnip.Core/Resources/vi*.json`. There are no other languages; a test fails when a translation is missing.
- Pictures, texts and keys of the user never go anywhere except to the service that the user chose.

## Tests and releases

- Zero warnings, zero errors, no program left running after the tests.
- Tests with `--live` use the real desktop, mouse and clipboard. Run them only on a computer where nobody is working at that moment.
- Release notes are written in English, in `CHANGELOG.md` and in the GitHub release alike.
- The version is in `Directory.Build.props`.
- Do not commit, push or publish without a request.

<!-- awaui-debug -->
For AwAUI desktop UI changes, use the awaui-debug skill (.agents/skills/awaui-debug/SKILL.md). Reuse a live session, snapshot before editing and verify the hot-reloaded UI before finishing.

<!-- awaui-rules -->
## AwAUI Coding & Performance Guardrails
- **Intrinsics & casing**: Only 7 runtime-supported intrinsic tags exist (`div`, `text`, `span`, `img`, `input`, `textarea`, `svg`; `<path>` inside `<svg>` only; `<canvas>` reports `AW4012`) using lowercase `class="..."`; C#/`.awaui` components use PascalCase `Class="..."`.
- **State & `PropsEqual` stability**: Prefer `[State]` / `[Computed]` / `[Motion]` in `.awaui` `@code` over eager field initializers. Never pass loop-capturing lambdas (`() => Select(item)`) or fresh `.ToList()` collections as child props in `@foreach`; pass data props + stable method groups. Use `{ get; set; }` for mutable props (`init` changes remount subtrees). Read `.Peek()` / `Reactive.Untrack(...)` outside `Build()`, and wrap multi-state writes in `Reactive.Batch(...)`.
- **Zero-rebuild 60–120fps updates**: Never mutate `State<T>.Value` inside `UIClock.Schedule`, `OnPointerMove`, or `OnScroll`, and never read `ScrollController.ReactiveOffset*` in `Build()`. Drive transforms, opacity, and scroll-linked effects with `[Motion]` + `BindVisual` / `Element.SetVisualOverride(in VisualProps)` (use `SetStyleOverride` only for layout-dimension springs). Call `SetPointerCapture` during pointer drags and dispose timers in `OnUnmount()`.
- **Lists & virtualization**: Always put stable `@key` on `@foreach` items. Virtualize collections over ~100 items with `ItemsRepeater` with an explicit constrained viewport (`height`/`max-height` or `flex: 1; min-height: 0`), fixed `ItemHeight`, and cached `ItemTemplate`/`ItemKey` delegates. Keep list rows free of per-row `style="..."`, `id`, `position: relative`, `opacity < 1`, or `transform` to preserve O(1) StyleSharing and O(log N) culling/hit-testing.
- **Styling, text, images & MVVM**: Prefer static CSS classes (`ClassValue.Cx`) over interpolated `style="..."`; avoid universal selectors like `.list :nth-child(odd)` (write `.list > .row:nth-child(odd)`), heavy `backdrop-filter`, and unnecessary `position: sticky` on scroll views; use `rgba(...)` instead of `opacity < 1` on non-leaf containers. Use `Text.BindFormatted` + `contain: layout size` for fast-changing numbers, set `<Image Width Height />` + stable `key` on `ImageSource.FromBytes`/`FromStream`, and use compiled `ObservableStateAdapter.For(...)` disposed in `OnUnmount()` instead of reflection string-path `Binding` or `ToState`/`ToComputed`.
- **Full AI reference**: `https://awaui.com/llms/rules.txt` (or `/llms.txt` for task-scoped packs; append `?locale=zh-CN` for Chinese).
