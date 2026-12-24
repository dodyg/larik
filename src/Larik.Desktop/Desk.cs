using Goo;
using Larik.Contracts;
using Larik.Editor;

namespace Larik.Desktop;

/// <summary>The choosers of the machine, so that window actions can be exercised without one.</summary>
internal interface IPicker
{
    Task<string?> FolderAsync(string title);

    Task<string?> OpenFileAsync(string title, string label, string extensions);

    Task<string?> SaveFileAsync(string title, string suggestedName);
}

/// <summary>A question that has to be answered before something is done.</summary>
internal sealed record Confirmation(string Title, string Body, Func<Task> Yes, bool Destructive = false);

/// <summary>
/// What the window shows of one project: the chosen item, the two panes, the last message and any
/// open question. Every window control acts through here, so tests can drive the same actions.
/// </summary>
internal sealed class Desk
{
    public Desk(Workspace workspace, IPicker picker)
    {
        (Workspace, Picker) = (workspace, picker);
        Selected = workspace.LastDocument;
        Refresh();
    }

    public Workspace Workspace { get; }

    public IPicker Picker { get; }

    public EditorTheme Theme { get; } = EditorTheme.Light;

    /// <summary>The item chosen in the binder: a document, a folder or one of the three roots.</summary>
    public Guid? Selected { get; private set; }

    /// <summary>The document in the panes.</summary>
    public Guid? Document { get; private set; }

    public EditorPane? Left { get; private set; }

    public EditorPane? Right { get; private set; }

    public Inspector? Inspector { get; private set; }

    /// <summary>Why the last action did nothing, or what it did.</summary>
    public string Message { get; private set; } = "";

    public Confirmation? Question { get; private set; }

    public event Action? Changed;

    /// <summary>Items left out of the next export only. Items excluded in their details are always out.</summary>
    public HashSet<Guid> LeftOut { get; } = [];

    /// <summary>Folders whose title the next export leaves out, and documents whose title it adds.</summary>
    public HashSet<Guid> Retitled { get; } = [];

    /// <summary>What a view holds open for this project, released when it closes.</summary>
    public List<IDisposable> Owned { get; } = [];

    public void Select(Guid id)
    {
        Selected = id;
        Message = "";
        Refresh();
    }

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

            Left = Workspace.Show(0, found);
            Right = Workspace.Show(1, found);
        }
        else
        {
            (Left, Right, Inspector) = (null, null, null);
        }

        Document = next;
        Selected ??= next;
        Changed?.Invoke();
    }

    public static string Explain(Rejection rejection) => rejection switch
    {
        Rejection.SystemArea => "Manuscript, Research and Trash cannot be changed.",
        Rejection.UnknownNode => "The item is not there any more.",
        Rejection.Cycle => "An item cannot go inside itself.",
        Rejection.InvalidPosition => "It cannot move further that way.",
        Rejection.AlreadyInTrash => "The item is in Trash.",
        Rejection.NotInTrash => "Only an item in Trash can do that.",
        Rejection.ParentMissing => "Its former folder is gone. Choose a folder, then restore into it.",
        Rejection.ParentNotWritable => "Nothing can be put there.",
        Rejection.InvalidText => "That text cannot be used. A title is one short line and not empty.",
        Rejection.StaleRevision or Rejection.StaleVersion => "The text changed or could not be saved. Try again.",
        _ => $"Not done: {rejection}.",
    };
}
