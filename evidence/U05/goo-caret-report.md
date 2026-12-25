# TextEditor: caret and clicks are wrong below an edit

Draft for https://github.com/obselate/goo/issues/new?template=bug.yml, in the order of that form. Not sent.

**Area:** Text

## Summary

After typing in a `TextEditor`, the lines below the edit keep their old source offsets. Two things go wrong:

- After typing at the end of a paragraph, the caret is drawn on a line below. The text itself goes in at the right place.
- A click in a paragraph below the edit puts the caret as many characters off as were typed. What is typed next goes into the wrong place in the document.

## Minimal reproduction

`repro.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Goo" Version="0.34.2" />
  </ItemGroup>
</Project>
```

`Program.cs`:

```csharp
using Goo;
using Goo.Embedding;

Application.Renderer = RendererPreference.Software;

// 1. The caret after typing at the end of a paragraph.
using (var host = new Host("First.\n\nSecond.\n"))
{
    host.PlaceCaret(6);
    Console.WriteLine($"caret before typing: y={host.Caret(6).Y:0}");
    host.Type(" ");
    host.Type("f");
    Console.WriteLine($"caret after typing:  y={host.Caret(8).Y:0} (offset {host.Controller.Selection.Active.Offset})");
}

// 2. A click below an edit.
using (var host = new Host("First.\n\nSecond.\n\nThird line here.\n"))
{
    var here = host.Caret(host.Text.IndexOf("here"));
    host.PlaceCaret(6);
    host.Type("abcd");
    host.Click(here);
    host.Type("#");
    Console.WriteLine($"clicked before 'here': {host.Text.Replace("\n", "/")}");
}

sealed class Host : EmbeddedWindowHost
{
    readonly ElementHandle handle = new();

    public Host(string text)
    {
        Controller = new TextEditorController(new TextDocument(text));
        new Window { Root = new Page(Controller, handle) }.Attach(this);
        Resize(400, 300, 400, 300);
        SetFocused(true);
        Frame();
        handle.Focus();
        Frame();
    }

    public TextEditorController Controller { get; }
    public string Text => Controller.Document.GetText();

    public void Frame() => RenderFrame(TimeSpan.FromMilliseconds(16));
    public void PlaceCaret(int offset) { Controller.Selection = new(new(offset), new(offset)); Frame(); }
    public void Type(string text) { Input.CommitText(text); Frame(); }
    public ElementRect Caret(int offset) => handle.GetTextCaretRect(new TextPosition(offset), TextCoordinateSpace.Window)!.Value;

    public void Click(ElementRect at)
    {
        var (x, y) = (at.X + 1, at.Y + at.Height / 2);
        Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
        Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 0);
        Frame();
    }

    protected override void RequestFrame() { }
}

sealed class Page(TextEditorController controller, ElementHandle handle) : Cell
{
    protected override Blob Build() => new Column(new TextEditor(controller) { Handle = handle, FlexGrow = 1, FlexBasis = 0, MinHeight = 0 })
    {
        Width = Length.Percent(100),
        Height = Length.Percent(100),
    };
}
```

Run it with `dotnet run`. It opens no window. It also happens in an ordinary window: put the caret at the end of a paragraph that has an empty line below it, and type a space and a letter.

## Expected behavior

```text
caret before typing: y=1
caret after typing:  y=1 (offset 8)
clicked before 'here': First.abcd//Second.//Third line #here./
```

## Actual behavior

```text
caret before typing: y=1
caret after typing:  y=39 (offset 8)
clicked before 'here': First.abcd//Second.//Third l#ine here./
```

Four characters were typed, and the click lands four characters early.

**Likely cause**, from reading the source at c6ecf68d (0.34.2): `TextEditorRenderState.DocumentChanged` in `Goo/Rendering/TextEditorLayouts.gs` keeps the cached paragraphs that an edit does not touch and rebases only `EdParaLayout.Source`:

```
if hit { evictAt(i) } else { p.Source = rebaseTextRange(p.Source, change.Changes) }
```

The visual lines inside it keep the old `SourceStart` and `SourceEnd`, and so do `EdPara.Source` and the `Source` of its segments. `Paragraph(source, key)` then finds the entry by its rebased range and reuses the old lines. `lineIndex` and `mapParaOff` read those old offsets.

Either of these should fix it: move the offsets in the lines, the paragraph and its segments along with `EdParaLayout.Source`, or evict the paragraphs whose range moved. I have not built Goo with a change.

**Workaround:** attach an extra `TextPresentationLayer` and call `ReplaceStyles` on it with one zero-length style in `TextDocument.Changed`. That clears the cached paragraphs. It costs a new layout of the visible lines on every edit.

## Goo version

0.34.2. Also seen with 0.34.1. The code above is unchanged on the default branch at bcef8c85 (2026-12-24), which I did not build.

## Environment

Windows 11 (10.0.26300), ARM64. C# app, no G# SDK.

## GPU and driver version

Qualcomm Adreno X1-85, 31.0.112.0. The reproduction uses the software renderer.

## dotnet --info

```text
.NET SDK:
 Version:           11.0.101
 Commit:            d203efbcc9

Runtime Environment:
 OS Name:     Windows
 OS Version:  10.0.26300
 OS Platform: Windows
 RID:         win-arm64

Host:
  Version:      11.0.1
  Architecture: arm64
  Commit:       d203efbcc9
```

## Last known working version

Unknown.

## Checks

- Searched for an existing issue on 2026-12-25 ("TextEditor", "caret", and the open issues): none describes this.
- The reproduction uses Goo directly.
