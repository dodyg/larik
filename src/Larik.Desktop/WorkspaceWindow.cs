using Goo;
using Goo.Widgets;
using Larik.Editor;
using Larik.Reactive;

namespace Larik.Desktop;

/// <summary>What the column beside the editors shows.</summary>
internal enum Side
{
    Metadata,
    Revise,
    Find,
    Library,
    Modules,
    Settings,
}

/// <summary>The window: the launcher, or the binder, editors and inspector of one project.</summary>
internal sealed class WorkspaceWindow : Cell
{
    private readonly Launcher launcher;
    private Desk? shown;
    private BinderPanel? binder;
    private CommandBar? commands;
    private ReviseView? revise;
    private Side side;
    private LibraryView? library;
    private double split = 0.5;
    private bool outlining;
    private OutlineChoice choice = new();
    private bool boarding;
    private BoardView? board;
    private bool splitting;
    private bool previewing;
    private TextPreview? preview;
    private bool beside = true;
    private bool binding = true;
    private bool header = true;
    private bool reading;
    private ReaderView? reader;
    private bool continuous;
    private Navigator? navigator;
    private readonly FocusMode focus = new();
    private ThemeService? themes;
    private ThemeView? looks;
    private Window? watched;
    private FormatBar? formats;
    private CaretList? emoji;
    private readonly ElementHandle page = new();
    private ScriptsView? scripts;
    private bool scripting;
    private HelpView? help;
    private bool helping;
    private ModulesView? modules;
    private bool managing;
    private WritingDaysView? days;
    private bool counting;
    private SourcesView? sourcesPage;
    private ImagesView? imagesPage;
    private bool listing;

    /// <summary>Whether the page that lists is the one of images, not of sources.</summary>
    private bool pictures;
    private OutlinerView? outliner;

    /// <summary>What was chosen in the binder when the help or the modules were opened. Another choice is shown instead.</summary>
    private Guid? helpedAt;

    internal WorkspaceWindow(Launcher launcher, ThemeService? themes = null)
    {
        (this.launcher, this.themes) = (launcher, themes);
        launcher.Changed += Rebuild;
    }

    public static int Run(string? directory)
    {
        BundledFonts.Register();
        Goo.Application.Configure("Larik", "0.1.0", "dev.larik.prototype");
        // A second "open" of the same project goes to the window that has it, before anything is opened.
        Window? shown = null;
        Goo.Application.Activated += _ => shown?.RequestActivation();
        using var instance = directory is null ? null : Goo.Application.AcquireSingleInstance(
            ["open", directory], Diagnostics.InstanceScope(directory), null);
        if (directory is not null && instance is null)
        {
            return 0;
        }

        var device = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Larik", "projects");
        var ui = new GooDispatcher();
        var services = new WorkspaceServices(
            ui, TimeProvider.System, device, DeviceActor.Read(device), Sounds: new WindowsSounds());
        var picker = new WindowPicker();
        var launcher = new Launcher(services, picker);
        if (directory is null)
        {
            launcher.Resume();
        }
        else
        {
            if (Directory.Exists(directory))
            {
                launcher.Open(directory);
            }
            else
            {
                using var created = Workspace.Create(directory, ProjectTemplate.Novel, "Untitled", services);
                ui.Finish(created.CloseAsync(), TimeSpan.FromSeconds(10));
                launcher.Open(directory);
            }

            if (launcher.Desk is null)
            {
                Console.Error.WriteLine(launcher.Message);
                return 1;
            }
        }

        var window = new Window
        {
            Title = "Larik",
            Icon = Logo.Icon(),
            Size = Preferred,
            MinSize = new LayoutSize(900, 560),
            InitiallyVisible = false,
            Root = new WorkspaceWindow(launcher, new ThemeService(services.PreferencesDirectory)),
        };
        shown = window;
        picker.Window = window;
        launcher.Window = window;
        // The last saves need the window, so it goes after them.
        window.OnClosing = () =>
        {
            if (window.CapturePlacement() is { } place)
            {
                WindowPlaces.Save(services.PreferencesDirectory, place);
            }

            return launcher.MayLeave(window.Close);
        };
        // Some Windows builds take a click on the system's own caption buttons and then do nothing.
        WindowChrome.ReplaceTitlebar(window);
        using var power = new PowerEvents(
            () =>
            {
                // Windows waits only briefly, so the save is asked for and given a moment.
                var saved = new TaskCompletionSource();
                services.Ui.Post(async () =>
                {
                    if (launcher.Desk is { } desk)
                    {
                        await desk.Workspace.SuspendAsync();
                    }

                    saved.SetResult();
                });
                saved.Task.Wait(TimeSpan.FromSeconds(1.5));
            },
            () => services.Ui.Post(() =>
            {
                if (launcher.Desk is { } desk && !desk.Workspace.Revalidate())
                {
                    desk.Say("The project folder changed while the computer slept. Save a copy before going on.");
                }
            }));
        window.Open();
        if (WindowPlaces.Load(services.PreferencesDirectory) is not { } kept || !window.RestorePlacement(kept))
        {
            Place(window);
        }

        window.Show(true);
        Goo.Application.Run(window);

        if (launcher.Desk is not { Workspace: var workspace })
        {
            return 0;
        }

        // Windows is shutting down and did not ask, so finish the saves here and say what could not be written.
        launcher.Remember(workspace.Folder);
        var closing = workspace.CloseAsync();
        if (!ui.Finish(closing, TimeSpan.FromSeconds(10)) || closing is not { IsCompletedSuccessfully: true, Result: true })
        {
            var rescue = Path.Combine(
                services.PreferencesDirectory, $"unsaved-{DateTime.Now:yyyyMMdd-HHmmss}");
            workspace.SaveCopy(rescue);
            Console.Error.WriteLine($"Unsaved changes were written to {rescue}");
            workspace.Dispose();
            return 1;
        }

        return 0;
    }

    private static LayoutSize Preferred => new(1200, 800);

    /// <summary>
    /// The normal size on a display with this much room, in layout units. It stays clearly smaller
    /// than the display, or restoring a maximized window would look as if nothing happened.
    /// </summary>
    internal static LayoutSize Fit(double width, double height) =>
        new(Math.Min(Preferred.Width, width * 0.75), Math.Min(Preferred.Height, height * 0.8));

    /// <summary>The display is known only once the window is open, so it opens hidden and is placed then.</summary>
    private static void Place(Window window)
    {
        if (window.GetCurrentDisplay() is not { UsableBounds: { } room } || window.PixelScale <= 0)
        {
            return;
        }

        var scale = window.PixelScale;
        var size = Fit(room.Width / scale, room.Height / scale);
        window.Size = size;
        window.X = (int)(room.X + ((room.Width - (size.Width * scale)) / 2));
        window.Y = (int)(room.Y + ((room.Height - (size.Height * scale)) / 2));
    }

    protected override Blob Build()
    {
        if (themes is not null)
        {
            Watch();
            Look.Use(themes.Snapshot);
        }

        return Theme.Scope(Look.Theme, Framed, null!, "window");
    }

    /// <summary>Follows the Windows theme, contrast mode and text size.</summary>
    private void Watch()
    {
        if (launcher.Window is not { } window)
        {
            return;
        }

        if (!ReferenceEquals(watched, window))
        {
            watched = window;
            window.PreferencesChanged += _ => Rebuild();
        }

        var preferences = window.Preferences;
        themes!.System = new(
            preferences.Theme == SystemTheme.Dark, preferences.HighContrast == true, preferences.TextScaleFactor ?? 1);
    }

    /// <summary>The title bar with its minimize, maximize and close buttons, over everything else.</summary>
    private Blob Framed() => new Column(
        new WindowChrome { Title = "Larik", Leading = Logo.Draw(18), Style = new Style { BackgroundColor = Look.Panel, FlexShrink = 0 } },
        new Column(Content()) { FlexGrow = 1, FlexBasis = 0, MinHeight = 0 })
    {
        Width = Length.Percent(100),
        Height = Length.Percent(100),
        BackgroundColor = Look.Panel,
    };

    private Blob Content()
    {
        if (launcher.Desk is not { } desk)
        {
            if (shown is not null)
            {
                (shown, help, helping) = (null, null, false);
            }

            launcher.Help = () =>
            {
                var keys = Navigator.KeysOf(launcher.PreferencesDirectory);
                (help, helping) = (new HelpView(() => HelpTopics.All(keys, null), Rebuild), true);
                Rebuild();
            };
            return helping
                ? help!.View("en", () =>
                {
                    helping = false;
                    Rebuild();
                })
                : launcher.View();
        }

        if (!ReferenceEquals(shown, desk))
        {
            (shown, binder, commands, outlining) = (desk, new BinderPanel(desk), new CommandBar(desk, launcher), false);
            (revise, side) = (new ReviseView(desk), Side.Metadata);
            (board, boarding, choice) = (new BoardView(desk, binder), false, new());
            board.Write = () =>
            {
                boarding = false;
                Rebuild();
                desk.Workspace.Ui.Post(() => desk.Pane?.Handle.Focus());
            };
            library = new LibraryView(desk);
            desk.Owned.Add(library);
            preview = new TextPreview(desk, library, Rebuild);
            revise.Spelling = library.Spelling;
            (reader, continuous) = (new ReaderView(desk) { Pictures = (lines, widest) => library.Pictures(lines, widest, small: false) }, false);
            navigator = new Navigator(desk, desk.Workspace.PreferencesDirectory) { Library = library };
            desk.Actions.Keys = navigator.Keys;
            navigator.Elsewhere = command => Aid(desk, command);
            (help, helping) = (new HelpView(() => HelpTopics.All(navigator.Keys, desk.Workspace), Rebuild), false);
            outliner = new OutlinerView(desk, Rebuild)
            {
                Mode = () => Mode(desk),
                Text = Writing,
                Input = () => launcher.Window?.Input,
                Shortcut = key => navigator!.Keys.Match(key.Key, key.Modifiers.HasCtrl, key.Modifiers.HasShift, key.Modifiers.HasAlt)
                    is { } command ? Formats.Find(command) : null,
            };
            (modules, managing) = (new ModulesView(library, desk, Rebuild), false);
            (days, counting) = (new WritingDaysView(desk, Rebuild), false);
            (sourcesPage, listing) = (new SourcesView(desk, library.References, Rebuild)
            {
                Back = () => Aid(desk, "sources"),
            }, false);
            imagesPage = new ImagesView(desk, library, Rebuild) { Back = () => Aid(desk, "images") };
            library.ShowImages = () => Aid(desk, "images");
            library.References.ShowAll = source =>
            {
                if (source is { } one)
                {
                    sourcesPage.Choose(one);
                }

                Aid(desk, "sources");
            };
            library.References.Outlined = () => outliner!.Applies;
            desk.Workspace.PrivateSession = () => navigator!.Private;
            library.ShowWritingDays = modules.ShowWritingDays = () => Aid(desk, "writingDays");
            commands.WritingDays = () => Aid(desk, "writingDays");
            navigator.WritingDays = () => Aid(desk, "writingDays");
            commands.Word = () => library.Publication.ExportWordAsync(fromPreview: false);
            var bar = commands;
            navigator.Project = () =>
            [
                Named("newFolder", () => Aid(desk, "newFolder")),
                Named("exportMarkdown", () => _ = Kit.Run(desk, bar.ExportAsync)),
                Named("exportWord", () => _ = Kit.Run(desk, bar.Word)),
                Named("backup", () => _ = Kit.Run(desk, bar.BackupAsync)),
                Named("closeProject", () => _ = Kit.Run(desk, launcher.CloseAsync)),
            ];

            Entry Named(string key, Action run) =>
                new(UiText.Get(navigator.Locale, key), run, "", "", UiText.Get(navigator.Locale, "project"));
            commands.Modules = library.ChooseModules = () =>
            {
                if (!managing || helping)
                {
                    Aid(desk, "modules");
                }
            };
            library.Explain = module =>
            {
                Aid(desk, "help");
                help.Open(module);
            };
            looks = themes is null ? null : new ThemeView(themes, Rebuild);
            emoji = new CaretList(Rebuild) { Offered = (kind, typed) => Offers(desk, kind, typed) };
            outliner.List = emoji;
            formats = new FormatBar(desk, navigator)
            {
                AddMetadata = paragraph =>
                {
                    if (desk.Document is { } open && desk.Selected != open)
                    {
                        desk.Select(open);
                    }

                    desk.Inspector!.NewScope = paragraph ? Larik.Markdown.MetadataScope.Paragraph : Larik.Markdown.MetadataScope.Document;
                    (side, beside) = (Side.Metadata, true);
                    Rebuild();
                    desk.Workspace.Ui.Post(() => desk.Inspector?.NewKeyBox.Focus());
                },
                Comment = () =>
                {
                    (side, beside) = (Side.Revise, true);
                    revise!.StartComment();
                },
                Split = () => { _ = Kit.Run(desk, revise!.SplitAsync); },
                PlaceImage = () => PlaceImage(desk),
                Mode = () => Mode(desk),
            };
            desk.Workspace.SaveStateChanged += FollowSaving;
            (scripts, scripting) = (null, false);
            if (OperatingSystem.IsWindows())
            {
                scripts = new ScriptsView(desk)
                {
                    Show = () =>
                    {
                        board?.KeepAll();
                        (boarding, outlining, continuous, scripting, helping, managing, counting, listing) = (false, false, false, true, false, false, false, false);
                        Rebuild();
                    },
                };
            }
        }

        // Turned off while its page was open: back to the text.
        scripting &= desk.Workspace.IsOn(ScriptsModule.Id);

        (helping, managing) = (helping && desk.Selected == helpedAt, managing && desk.Selected == helpedAt);
        counting &= desk.Selected == helpedAt && desk.Workspace.IsOn(WritingDaysModule.Id);
        listing &= desk.Selected == helpedAt;
        var outlined = outliner!.Applies;
        // Elsewhere the text is written in another way, which must not join the step the outliner holds open.
        if (!outlined || helping || managing || counting || listing || scripting || continuous || boarding || outlining)
        {
            outliner.Settle();
        }

        Blob center = helping ? help!.View(navigator!.Locale, () => Aid(desk, "help"))
            : managing ? modules!.View(navigator!.Locale, () => Aid(desk, "modules"))
            : counting ? days!.View(() => Aid(desk, "writingDays"))
            : listing ? pictures ? imagesPage!.View(launcher.Window) : sourcesPage!.View()
            : scripting && OperatingSystem.IsWindows() ? scripts!.View()
            : continuous ? Reading(desk)
            : boarding ? Boarding()
            : outlining ? OutlineView.Build(desk.Workspace, desk.Refresh, choice, scene =>
            {
                outlining = false;
                desk.Select(scene);
                Rebuild();
            })
            : desk.Left is null
            ? new Column(new EmptyState("This project has no document", "Add one with the New document button above the binder."))
            {
                FlexGrow = 1,
                JustifyContent = JustifyContent.Center,
            }
            : new Row([outlined ? outliner.View() : Editors(desk), .. beside ? [SidePanel(desk)] : Array.Empty<Blob>()])
            {
                FlexGrow = 1, MinHeight = 0,
            };
        // Going over the cards is not opening them.
        if (!boarding && !scripting && !helping && !managing && !counting && !listing)
        {
            navigator!.Observe();
        }

        // Always the same shape: a mounted editor cannot move to another parent.
        var tabs = !helping && !managing && !counting && !listing && !continuous && !outlining && !boarding && !scripting && header && navigator!.Tabs.Count > 1;
        center = new Column(tabs ? TabStrip(desk) : new Column(), center) { FlexGrow = 1, MinHeight = 0 };

        return new Column(
            header ? Header(desk) : new Column(),
            new Row(binding ? binder!.View() : new Column(), new Column(center) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0, MinHeight = 0 })
            {
                FlexGrow = 1,
                FlexBasis = 0,
                MinHeight = 0,
            },
            Footer(desk),
            formats!.Menu(launcher.Window),
            emoji!.View(page),
            binder!.Overlays(launcher.Window),
            desk.Actions.Dialog(),
            Kit.Dialog(desk))
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            BackgroundColor = desk.Theme.Canvas,
            Handle = page,
            OnKeyDown = key => formats!.Key(key) || Shortcut(desk, key) || commands!.Key(key) || revise!.Key(key) || desk.Actions.Key(key),
            Direction = UiText.RightToLeft(navigator!.Locale) ? Direction.RightToLeft : Direction.LeftToRight,
        };
    }

    /// <summary>Starts an image at the caret, as typing ![ does, so that the list opens.</summary>
    private static void PlaceImage(Desk desk)
    {
        if (desk.Pane is not { } pane)
        {
            desk.Say("Open a document first.");
            return;
        }

        var end = new TextPosition(pane.Range.End);
        pane.Controller.Selection = new(end, end);
        pane.Handle.Focus();
        pane.Controller.Execute(new TextCommand(TextCommandKind.Insert, false) { Text = "![" });
    }

    /// <summary>The documents, sources or images the list at the caret shows for what was typed.</summary>
    private IReadOnlyList<Choice> Offers(Desk desk, Offer kind, string typed)
    {
        if (kind == Offer.Image)
        {
            var images = desk.Workspace.Assets
                .Where(a => typed.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .All(w => $"{a.Title} {a.FileName}".Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                .OrderByDescending(a => a.Title.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase))
                .ThenBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase)
                .Take(99)
                .Select(a => new Choice(a.Title, Larik.Assets.Usage.Markdown(a.AssetId, a.Title), Picture: () => library!.Thumbnail(a, 32, 22)));
            // Last, so that Enter right after ![ places an image and does not open a file. An outline has no caret for it.
            return typed.Length > 0 || outliner!.Applies
                ? [.. images]
                : [.. images, new Choice("Add from file\u2026", "", Run: () => _ = Kit.Run(desk, library!.PlaceFromFileAsync))];
        }

        if (kind == Offer.Link)
        {
            return [.. desk.Workspace.CompleteLink(typed.Trim()).Take(100)
                .Select(t => new Choice(t.Path, Larik.Application.Links.Markdown(t.NodeId, t.Title)))];
        }

        var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return [.. desk.Workspace.Sources.Select(source =>
            {
                var about = Larik.Publishing.References.Describe(source.Csl);
                var all = $"{source.Key} {about.Authors} {about.Year} {about.Title}";
                return (source.Key, about, All: all);
            })
            .Where(s => words.All(w => s.All.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(s => s.Key.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            .ThenBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
            .Select(s => new Choice(
                $"{s.Key}  \u00b7  {s.about.Authors.Split('\n')[0].Split(',')[0]} {s.about.Year} {s.about.Title}".TrimEnd(), $"@{s.Key}"))];
    }

    /// <summary>Long enough that steady typing does not redraw the counts around it.</summary>
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(300);

    private string savingShown = "";
    private IDisposable? pausing;

    /// <summary>
    /// Draws the window again when what is said about saving changes, and otherwise once typing pauses:
    /// the editor draws each letter itself.
    /// </summary>
    private void FollowSaving()
    {
        pausing?.Dispose();
        pausing = null;
        if (commands is null || shown is not { } desk)
        {
            return;
        }

        if (commands.SaveState != savingShown)
        {
            savingShown = commands.SaveState;
            Rebuild();
        }

        pausing = new Timers(desk.Workspace.Time, desk.Workspace.Ui).After(TypingPause, () =>
        {
            desk.Left?.Buffer.Settle();
            Rebuild();
        });
    }

    private Blob TabStrip(Desk desk)
    {
        var strip = (Row)Kit.Line([.. navigator!.Tabs.Select(id => Kit.Press(
            (navigator.Pinned.Contains(id) ? "• " : "") + navigator.Title(id),
            () => navigator.Open(id), id == desk.Document ? ButtonVariant.Primary : ButtonVariant.Ghost))]);
        strip.Padding = new Edges(8, 4);
        return strip;
    }

    private bool Shortcut(Desk desk, KeyEvent key)
    {
        var modifiers = key.Modifiers;
        if (navigator!.Keys.Match(key.Key, modifiers.HasCtrl, modifiers.HasShift, modifiers.HasAlt) is not { } command
            || key.IsComposing && command is not ("focusMode" or "typewriter" or "paragraphFocus")
            || (command == "emoji" || Formats.Find(command) is not null) && desk.Pane?.Controller.IsFocused != true)
        {
            return false;
        }

        // Looked at before the search box takes the focus and the box takes its place.
        var selected = command == "findText" ? Selected(desk) : "";
        Kit.Run(desk, () => navigator.Run(command));
        if (command is "quickOpen" or "commandSearch" or "gotoLine" or "headings" or "recent" or "findText")
        {
            ToText();
            (side, beside) = (Side.Find, true);
            if (command == "findText")
            {
                navigator.Find(selected);
            }

            Rebuild();
            desk.Workspace.Ui.Post(() =>
            {
                navigator.Field.Focus();
                // What is there from before is replaced by what is typed next.
                if (command == "findText" && navigator.Query.Length > 0)
                {
                    navigator.Field.SelectText(0, navigator.Query.Length);
                }
            });
        }

        return true;
    }

    /// <summary>The words selected in the text being written, when they are on one line.</summary>
    private string Selected(Desk desk)
    {
        if (desk.Pane is not { Controller.IsFocused: true } pane)
        {
            return "";
        }

        var (from, to) = (pane.Range.Start, pane.Range.End);
        var text = pane.Buffer.Text;
        return to > from && to <= text.Length && text.AsSpan(from, to - from).IndexOfAny('\r', '\n') < 0 ? text[from..to] : "";
    }

    /// <summary>Back from any other page to the one the text is written on.</summary>
    private void ToText()
    {
        board?.KeepAll();
        (continuous, boarding, outlining, scripting, helping, managing, counting, listing) = (false, false, false, false, false, false, false, false);
    }

    /// <summary>Focus mode and the writing aids.</summary>
    private bool Aid(Desk desk, string command)
    {
        if (command == "focusMode")
        {
            board?.KeepAll();
            (boarding, scripting, helping, managing, counting, listing) = (false, false, false, false, false, false);
            var next = focus.Toggle(new(splitting, beside, outlining, binding, header, previewing));
            (splitting, beside, outlining, binding, header, previewing) =
                (next.Splitting, next.Beside, next.Outlining, next.Binder, next.Header, next.Previewing);
            // What had the focus may be hidden now, and without a focus no key would lead back.
            desk.Workspace.Ui.Post(() => desk.Pane?.Handle.Focus());
        }
        else if (command == "help")
        {
            board?.KeepAll();
            (helping, helpedAt, counting, listing) = (!helping, desk.Selected, false, false);
            desk.Workspace.Ui.Post(() => (helping ? help!.Field : managing ? modules!.Field : desk.Pane?.Handle)?.Focus());
        }
        else if (command == "modules")
        {
            board?.KeepAll();
            // From the help it comes to the front.
            (managing, helping, counting, listing, helpedAt) = (helping || counting || listing || !managing, false, false, false, desk.Selected);
            if (managing)
            {
                _ = Kit.Run(desk, desk.Workspace.ReconcileModulesAsync);
            }

            desk.Workspace.Ui.Post(() => (managing ? modules!.Field : desk.Pane?.Handle)?.Focus());
        }
        else if (command == "writingDays")
        {
            board?.KeepAll();
            (counting, helping, managing, listing, helpedAt) = (!counting, false, false, false, desk.Selected);
            if (counting)
            {
                days!.Open();
            }

            desk.Workspace.Ui.Post(() => (counting ? days!.Field : desk.Pane?.Handle)?.Focus());
        }
        else if (command is "sources" or "images")
        {
            board?.KeepAll();
            var images = command == "images";
            (listing, helping, managing, counting, helpedAt) = (!listing || pictures != images, false, false, false, desk.Selected);
            pictures = images;
            desk.Workspace.Ui.Post(() => (listing ? images ? imagesPage!.Field : sourcesPage!.Field : desk.Pane?.Handle)?.Focus());
        }
        else if (command is "newDocument" or "newFolder")
        {
            ToText();
            // The title is typed in the binder.
            binding = true;
            binder!.AddAndName(command == "newFolder" ? Larik.Contracts.NodeKinds.Folder : Larik.Contracts.NodeKinds.Document);
        }
        else if (command == "emoji")
        {
            if (desk.Pane is not { } pane)
            {
                desk.Say("Open a document first.");
                return true;
            }

            pane.Handle.Focus();
            if (!emoji!.Open(pane))
            {
                desk.Say($"Type a colon and the beginning of an emoji name, such as :smi, and then press {navigator!.Keys["emoji"]}.");
            }
        }
        else if (command == "preview")
        {
            // Both take the place beside the text.
            (previewing, splitting) = (!previewing, false);
            if (!previewing)
            {
                preview!.Stop();
            }
        }
        else if (command == "binder")
        {
            binding = !binding;
            if (!binding)
            {
                // What had the focus may be hidden now, and without a focus no key would lead back.
                desk.Workspace.Ui.Post(() => desk.Pane?.Handle.Focus());
            }
        }
        else if (themes is not null && command == "typewriter")
        {
            themes.Save(themes.Current with { Typewriter = !themes.Current.Typewriter });
        }
        else if (themes is not null && command == "paragraphFocus")
        {
            themes.Save(themes.Current with { ParagraphFocus = !themes.Current.ParagraphFocus });
        }
        else
        {
            return false;
        }

        Rebuild();
        Follow(desk);
        return true;
    }

    /// <summary>After the caret moves: dim the other paragraphs and keep its line in place.</summary>
    private void Follow(Desk desk)
    {
        if (previewing)
        {
            preview!.FollowCaret();
        }

        if (themes is null || desk.Left is not { } pane)
        {
            return;
        }

        var (current, snapshot) = (themes.Current, themes.Snapshot);
        pane.DimOthers(current.ParagraphFocus ? Themes.Color(Themes.Faded(snapshot, current.Dim)) : null);
        if (current.Typewriter)
        {
            pane.CenterCaret(current.CaretHeight);
        }
    }

    private Blob Boarding()
    {
        board!.RightToLeft = UiText.RightToLeft(navigator!.Locale);
        return board.View(launcher.Window);
    }

    private Blob Reading(Desk desk)
    {
        var profile = themes?.Current.Reading ?? Appearance.Default.Reading;
        return reader!.View(profile, Themes.Families(Themes.Family(profile.Font, FontChoices.Installed), serif: true), () =>
        {
            continuous = false;
            Rebuild();
        });
    }

    /// <summary>The choice of how the open document is edited.</summary>
    private Blob Mode(Desk desk)
    {
        Blob Choice(Icon icon, string name, bool outlined) => Kit.Picture(icon, name, () =>
        {
            Kit.Run(desk, () => outliner!.Choose(outlined));
            Rebuild();
        }, outliner!.Applies == outlined);

        return new Row(Choice(Icon.Markdown, "Edit as Markdown", false), Choice(Icon.Outline, "Edit as outline", true))
        {
            Gap = 4, AlignItems = AlignItems.Center, FlexShrink = 0,
        };
    }

    private Blob Header(Desk desk)
    {
        void Flip(ref bool value)
        {
            value = !value;
            Rebuild();
        }

        var writing = !helping && !managing && !counting && !listing && !continuous && !outlining && !boarding && !scripting && desk.Left is not null;
        // These act on the text being written, so the other pages do not have them.
        // What acts on the Markdown itself is not there for an outline.
        Blob[] tools = !writing ? [] : outliner!.Applies ? [Kit.Picture(Icon.Panel, "Side panel", () => Flip(ref beside), beside)] :
        [
            Kit.Picture(Icon.Columns, "Two views of the document", () =>
            {
                previewing = false;
                preview!.Stop();
                Flip(ref splitting);
            }, splitting),
            Kit.Picture(Icon.Panel, "Side panel", () => Flip(ref beside), beside),
            Kit.Picture(Icon.Book, reading ? "Use the writing text settings" : "Use the reading text settings", () => Flip(ref reading), reading, themes is null),
        ];
        return new Row(
            Kit.Picture(Icon.Binder, $"{(binding ? "Hide" : "Show")} the binder ({navigator!.Keys["binder"]})", () => navigator.Run("binder"), binding),
            commands!.NameView(),
            new Column(new ToggleGroup(
                [
                    new ToggleOption("write", "Write", null!, false), new ToggleOption("board", "Board", null!, false),
                    new ToggleOption("outline", "Overview", null!, false), new ToggleOption("read", "Read", null!, false),
                    .. desk.Workspace.IsOn(ScriptsModule.Id) ? [new ToggleOption("scripts", "Scripts", null!, false)] : Array.Empty<ToggleOption>(),
                ],
                helping || managing || counting || listing ? "" : scripting ? "scripts" : continuous ? "read" : boarding ? "board" : outlining ? "outline" : "write",
                id =>
                {
                    board!.KeepAll();
                    boarding = id == "board";
                    outlining = id == "outline";
                    continuous = id == "read";
                    scripting = id == "scripts";
                    (helping, managing, counting, listing) = (false, false, false, false);
                    if (continuous)
                    {
                        reader!.Open();
                    }

                    Rebuild();
                })
            {
                Density = Density.Compact,
                AccessibilityName = "View",
            }) { FlexShrink = 0 },
            Kit.Picture(Icon.Undo, commands!.UndoName, () => { _ = Kit.Run(desk, commands!.UndoAsync); }),
            Kit.Picture(Icon.Redo, commands!.RedoName, () => { _ = Kit.Run(desk, commands!.RedoAsync); }),
            new Column { FlexGrow = 1 },
            new Row(tools) { Gap = 8, AlignItems = AlignItems.Center, FlexShrink = 0 },
            Kit.Picture(Icon.Help, $"{UiText.Get(navigator!.Locale, "help")} ({navigator.Keys["help"]})", () => navigator.Run("help"), helping),
            commands!.View())
        {
            Gap = 8,
            Padding = new Edges(8, 14),
            AlignItems = AlignItems.Center,
            FlexShrink = 0,
            BackgroundColor = Look.Panel,
            BorderWidth = new Edges(0, 0, 1, 0),
            BorderColor = Look.Border,
        };
    }

    /// <summary>How the text being written is set.</summary>
    private Profile Writing() =>
        themes is null ? Appearance.Default.Writing : reading ? themes.Current.Reading : themes.Current.Writing;

    private Blob Editors(Desk desk)
    {
        // The text keeps a readable measure in a wide window.
        Blob Page(EditorPane pane)
        {
            pane.OnCommand(command =>
            {
                desk.Workspace.Typed(command);
                emoji!.Before(pane, command.Kind);
                desk.Workspace.Ui.Post(() => Follow(desk));
            });
            var view = pane.CreateView(desk.Theme, styled: false);
            view.Handle = pane.Handle;
            var profile = Writing();
            view.OnFocus = _ => desk.Use(pane);
            view.OnChange = change => emoji!.Follow(pane, change);
            view.OnKeyDown = emoji!.Key;
            view.OnBlur = _ => emoji.Close();
            view.OnWheel = _ => emoji.Close();
            view.OnPointerDown = press =>
            {
                emoji.Close();
                pane.Unmark();
                pane.Buffer.Settle();
                formats!.Press(pane, press);
            };
            view.FontFamily = Themes.Families(Themes.Family(profile.Font, FontChoices.Installed), serif: true);
            (view.FontSize, view.FontWeight) = (Look.Size(profile.Size), profile.Weight);
            (view.LineHeight, view.MaxWidth) = (profile.LineHeight, Look.Size(profile.Size) * profile.Width * 0.5);
            view.Padding = new Edges(28, 32);
            view.Placeholder = "Start writing\u2026";
            view.PlaceholderColor = desk.Theme.Secondary;
            return new Row(view) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0, MinHeight = 0, JustifyContent = JustifyContent.Center };
        }

        Blob Preview()
        {
            var profile = themes?.Current.Reading ?? Appearance.Default.Reading;
            return new Column(preview!.View(profile, Themes.Families(Themes.Family(profile.Font, FontChoices.Installed), serif: true)))
            {
                FlexGrow = 1, FlexBasis = 0, MinWidth = 0, MinHeight = 0, AccessibilityName = "Preview",
            };
        }

        var two = splitting || previewing;
        formats!.Previewing = previewing;
        // A mounted editor cannot move to another parent, so one view is a split with nothing beside it.
        return new Column(header ? formats!.View() : new Column(), new SplitPane
        {
            First = Page(desk.Left!),
            Second = previewing ? Preview() : splitting ? Page(desk.Right!) : new Column(),
            Value = two ? split : 1,
            Disabled = !two,
            DividerStyle = two ? null! : new Style { Display = Display.None },
            AccessibilityName = "Width of the two views",
            OnChange = value =>
            {
                split = value;
                Rebuild();
            },
        })
        {
            FlexGrow = 1,
            FlexBasis = 0,
            MinWidth = 0,
            MinHeight = 0,
        };
    }

    private static Icon PictureOf(Side side) => side switch
    {
        Side.Metadata => Icon.Tag,
        Side.Revise => Icon.Pencil,
        Side.Find => Icon.Search,
        Side.Library => Icon.Shelf,
        Side.Modules => Icon.Blocks,
        _ => Icon.Sliders,
    };

    private Blob SidePanel(Desk desk) => new Column(
        new Row(
            // Pictures leave room for all of them, so the name of the open one is written out.
            new Column(Kit.Strong(side.ToString())) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 },
            new Row([.. Enum.GetValues<Side>().Select(s => Kit.Picture(PictureOf(s), s.ToString(), () =>
            {
                side = s;
                Rebuild();
            }, s == side))]) { Gap = 4, FlexShrink = 0 })
        {
            Gap = 8,
            Padding = new Edges(10, 10, 10, 14),
            AlignItems = AlignItems.Center,
            FlexShrink = 0,
        },
        side switch
        {
            Side.Revise => revise!.View(),
            Side.Library => library!.View(launcher.Window),
            Side.Modules => library!.ModulesTab(),
            Side.Settings => looks?.Sections(navigator!.Settings()) ?? Kit.Scroll(navigator!.Settings()),
            Side.Find => navigator!.View(),
            // The fields belong to a document. A chosen folder has only its details and what it holds.
            _ when desk.Selected != desk.Document => Kit.Scroll(revise!.Details()),
            _ => InspectorView.Build(desk.Inspector!, [.. revise!.Details(), .. PlannedFields.For(desk)], desk.Theme, () => desk.Pane!.Range.Start, Rebuild),
        })
    {
        Width = 350,
        FlexShrink = 0,
        MinHeight = 0,
        BackgroundColor = Look.Panel,
        BorderWidth = new Edges(0, 0, 0, 1),
        BorderColor = Look.Border,
    };

    /// <summary>Whether everything is saved, the last message in full, and the length of the text.</summary>
    private Blob Footer(Desk desk)
    {
        var failed = desk.Workspace.SaveFailure is not null;
        var items = new List<Blob>
        {
            new Column { Width = 8, Height = 8, BorderRadius = 4, FlexShrink = 0, BackgroundColor = commands!.SaveColor },
            new Text(commands.SaveState) { FontSize = 12, Color = failed ? Look.Bad : Look.Body },
            new Text(desk.Message) { FontSize = 12, Color = Look.Muted, FlexGrow = 1, FlexBasis = 0, MinWidth = 0 },
        };
        if (desk.Document is { } open)
        {
            items.AddRange(desk.Workspace.ModuleStatus(open).Select(Kit.Muted));
            var outline = desk.Workspace.Outline();
            if (outline.Rows.FirstOrDefault(row => row.NodeId == open) is { } row)
            {
                items.Add(Kit.Muted($"{row.Own.Body:N0} words here"));
            }

            items.Add(Kit.Muted($"{outline.Manuscript.Body:N0} in the manuscript"));
        }

        return new Row([.. items])
        {
            Gap = 10,
            Padding = new Edges(5, 14),
            AlignItems = AlignItems.Center,
            FlexShrink = 0,
            BackgroundColor = Look.Panel,
            BorderWidth = new Edges(1, 0, 0, 0),
            BorderColor = Look.Border,
        };
    }
}

/// <summary>The system choosers of the open window.</summary>
internal sealed class WindowPicker : IPicker
{
    public Window? Window { get; set; }

    public Task<string?> FolderAsync(string title) =>
        ChooseAsync(FileDialogKind.Folder, new FileDialogOptions(title, "", false, [], ""));

    public Task<string?> OpenFileAsync(string title, string label, string extensions, string? folder = null) => ChooseAsync(
        FileDialogKind.OpenFile, new FileDialogOptions(title, folder ?? "", false, [new FileDialogFilter(label, extensions)], ""));

    public Task<string?> SaveFileAsync(string title, string suggestedName) =>
        ChooseAsync(FileDialogKind.SaveFile, new FileDialogOptions(title, "", false, [], suggestedName));

    private async Task<string?> ChooseAsync(FileDialogKind kind, FileDialogOptions options)
    {
        if (Window is not { } window)
        {
            return null;
        }

        var picked = await window.ShowFileDialogAsync(kind, options, default);
        return picked is [var first, ..] ? first.LocalPath : null;
    }
}
