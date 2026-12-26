using Goo;
using Larik.Contracts;
using Larik.Editor;
using Larik.Plugin.Abstractions;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>The choosers of the machine, so that window actions can be exercised without one.</summary>
internal interface IPicker
{
    Task<string?> FolderAsync(string title);

    Task<string?> OpenFileAsync(string title, string label, string extensions, string? folder = null);

    Task<string?> SaveFileAsync(string title, string suggestedName);
}

/// <summary>A question that has to be answered before something is done.</summary>
internal sealed record Confirmation(string Title, string Body, Func<Task> Yes, bool Destructive = false, string? Confirm = null);

/// <summary>
/// What the window shows of one project: the chosen item, the two panes, the last message and any
/// open question. Every window control acts through here, so tests can drive the same actions.
/// </summary>
internal sealed class Desk
{
    public Desk(Workspace workspace, IPicker picker)
    {
        (Workspace, Picker) = (workspace, picker);
        Folds = new(() => Changed?.Invoke());
        Actions = new(this);
        Selected = workspace.LastDocument;
        Refresh();
    }

    public Workspace Workspace { get; }

    public IPicker Picker { get; }

    public EditorTheme Theme => Look.Editor;

    /// <summary>The item chosen in the binder: a document, a folder or one of the three roots.</summary>
    public Guid? Selected { get; private set; }

    /// <summary>The document in the panes.</summary>
    public Guid? Document { get; private set; }

    public EditorPane? Left { get; private set; }

    public EditorPane? Right { get; private set; }

    /// <summary>The pane last written in. Commands on the text go there.</summary>
    public EditorPane? Pane => inRight && Right?.Handle.IsMounted == true ? Right : Left;

    /// <summary>Whether the newest change was to text rather than to the project, which is what undo takes back first.</summary>
    public bool TextIsNewest { get; private set; }

    private bool inRight;
    private EditorBuffer? watched;
    private Guid? newestAction;

    public Inspector? Inspector { get; private set; }

    /// <summary>Why the last action did nothing, or what it did.</summary>
    public string Message { get; private set; } = "";

    public Confirmation? Question { get; private set; }

    public event Action? Changed;

    /// <summary>Items left out of the next export only. Items excluded in their details are always out.</summary>
    public HashSet<Guid> LeftOut { get; } = [];

    /// <summary>Folders whose title the next export leaves out, and documents whose title it adds.</summary>
    public HashSet<Guid> Retitled { get; } = [];

    /// <summary>Which groups of the side column are open.</summary>
    public Folds Folds { get; }

    /// <summary>What modules add to the menus, and the proposal waiting for an answer.</summary>
    public ModuleActions Actions { get; }

    /// <summary>What a view holds open for this project, released when it closes.</summary>
    public List<IDisposable> Owned { get; } = [];

    /// <summary>Raised before another item is chosen, so that what is still in a box can be kept.</summary>
    public event Action? Leaving;

    public void Select(Guid id)
    {
        Message = "";
        if (id != Selected)
        {
            Leaving?.Invoke();
        }

        Selected = id;
        Refresh();
    }

    /// <summary>
    /// Follows a link pressed in formatted text: a document of the project is opened here, anything else
    /// in the browser. True when the app went to a document.
    /// </summary>
    public bool Open(Uri link)
    {
        if (ReaderText.Item(link) is not { } id)
        {
            Workspace.Browse(link);
            return false;
        }

        if (!Workspace.Nodes.Any(n => n.NodeId == id))
        {
            Say("That document is no longer in the project.");
            return false;
        }

        Select(id);
        return true;
    }

    public void Use(EditorPane pane) => inRight = ReferenceEquals(pane, Right);

    /// <summary>Formats the selection of the pane last written in, or says why it cannot.</summary>
    public bool Format(FormatKind kind)
    {
        if (Pane is not { } pane)
        {
            Say("Open a document first.");
            return false;
        }

        if (pane.Controller.Composition is not null)
        {
            Say("Finish the word being composed first.");
            return false;
        }

        var (start, end) = pane.Range;
        return Change(pane, Formatting.Edit(pane.Buffer.Text, start, end - start, kind));
    }

    /// <summary>Has a module's button make its change, unless the text moved on while it was thinking.</summary>
    public async Task UseAsync(ToolContribution tool)
    {
        if (Pane is not { } pane || pane.Controller.Composition is not null)
        {
            Say("Open a document and finish the word being composed first.");
            return;
        }

        var text = pane.Buffer.Text;
        var (start, end) = pane.Range;
        var made = await Workspace.Modules.RunAsync(tool, () => tool.Apply(text, start, end - start), null!);
        Workspace.Ui.Post(() =>
        {
            // A change that does not fit the text is dropped.
            if (made is { Inserted: not null } && Pane == pane && pane.Buffer.Text == text
                && made.Start >= 0 && made.Length >= 0 && made.Start + made.Length <= text.Length
                && made.SelectionStart >= 0 && made.SelectionLength >= 0
                && made.SelectionStart + made.SelectionLength <= text.Length - made.Length + made.Inserted.Length)
            {
                if (made.Length == 0 && made.Inserted.Length == 0)
                {
                    Say($"{(tool.Menu.Length > 0 ? tool.Menu : tool.Title)}: nothing to change.");
                    return;
                }

                Change(pane, new(made.Start, made.Length, made.Inserted, made.SelectionStart, made.SelectionLength));
                pane.Handle.Focus();
            }
        });
    }

    private bool Change(EditorPane pane, FormatEdit edit)
    {
        var text = pane.Buffer.Text;
        if (!Metadata.Kept(text, string.Concat(text.AsSpan(0, edit.Start), edit.Inserted, text.AsSpan(edit.Start + edit.Length))))
        {
            Say("Not formatted: that would change or detach private metadata.");
            return false;
        }

        pane.Buffer.Patch(edit.Start, edit.Length, edit.Inserted);
        pane.Controller.Selection = new(
            new Goo.TextPosition(edit.SelectionStart), new Goo.TextPosition(edit.SelectionStart + edit.SelectionLength));
        Say("");
        return true;
    }

    private void Typed() => TextIsNewest = true;

    public void Say(string message)
    {
        Message = message;
        Changed?.Invoke();
    }

    /// <summary>Reports a refused change instead of doing nothing.</summary>
    public void Report(Rejection rejection, string done = "")
    {
        Message = rejection == Rejection.None ? done : Explain(rejection);
        Refresh();
    }

    public void Ask(Confirmation question)
    {
        Question = question;
        Changed?.Invoke();
    }

    public async Task AnswerAsync(bool yes)
    {
        if (Question is not { } question)
        {
            return;
        }

        Question = null;
        if (yes)
        {
            await question.Yes();
        }

        Refresh();
    }

    /// <summary>Brings the panes in line with the project after a change.</summary>
    public void Refresh()
    {
        var nodes = Workspace.Nodes;
        if (Workspace.Undoable.FirstOrDefault()?.ActionId is var newest && newest != newestAction)
        {
            (newestAction, TextIsNewest) = (newest, false);
        }

        bool IsDocument(Guid? id) => id is { } known && nodes.Any(n => n.NodeId == known && n.Kind == NodeKinds.Document);

        var next = IsDocument(Selected) ? Selected
            : IsDocument(Document) ? Document
            : nodes.FirstOrDefault(n => n.Kind == NodeKinds.Document)?.NodeId;
        if (Selected is { } chosen && !Workspace.Roots.Contains(chosen) && nodes.All(n => n.NodeId != chosen))
        {
            Selected = next;
        }

        if (next is { } found)
        {
            var title = nodes.Single(n => n.NodeId == found).Title;
            if (Document != found || Inspector is null)
            {
                Inspector = new Inspector(Workspace, found, title);
            }

            Inspector.BinderTitle = title;

            Left = Workspace.Show(0, found);
            Right = Workspace.Show(1, found);
        }
        else
        {
            (Left, Right, Inspector) = (null, null, null);
        }

        if (watched != Left?.Buffer)
        {
            if (watched is not null)
            {
                watched.Changed -= Typed;
            }

            watched = Left?.Buffer;
            if (watched is not null)
            {
                watched.Changed += Typed;
            }
        }

        if (next is { } arrived && Document != arrived)
        {
            Workspace.TellSelected(arrived);
        }

        Document = next;
        Selected ??= next;
        Changed?.Invoke();
    }

    public static string Explain(Rejection rejection) => rejection switch
    {
        Rejection.SystemArea => "Manuscript, Research and Trash cannot be changed.",
        Rejection.UnknownNode => "The item is not there any more.",
        Rejection.NewerData => "A newer version of the module wrote this, so it is not changed.",
        Rejection.Cycle => "An item cannot go inside itself.",
        Rejection.InvalidPosition => "It cannot move further that way.",
        Rejection.AlreadyInTrash => "The item is in Trash.",
        Rejection.NotInTrash => "Only an item in Trash can do that.",
        Rejection.ParentMissing => "Its former folder is gone. Choose a folder, then restore into it.",
        Rejection.ParentNotWritable => "Nothing can be put there.",
        Rejection.InvalidText => "That text cannot be used. A title is one short line and not empty.",
        Rejection.StaleRevision or Rejection.StaleVersion => "The text changed or could not be saved. Try again.",
        Rejection.LinksWouldBreak => "A link points to a place in it, and that link would break.",
        Rejection.MetadataWouldMove => "That would expose, change or detach private metadata.",
        Rejection.ChangedSince => "Part of it changed since. Nothing was altered.",
        _ => $"Not done: {rejection}.",
    };
}
