using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>What the help says. The app's own topics are here; each module brings its own.</summary>
internal static class HelpTopics
{
    /// <summary>The topics of the app, then of the bundled modules, on or off, then of any other module that is on.</summary>
    /// <param name="workspace">The open project, or null on the start screen.</param>
    public static IReadOnlyList<HelpPage> All(Keymap keys, Workspace? workspace)
    {
        string State(string moduleId) => workspace is null ? ""
            : workspace.IsOn(moduleId) ? BundledModule.Knows(moduleId) && BundledModule.ScopeOf(moduleId) == ModuleScope.Device
                ? "On for every project on this computer." : "On in this project."
            : workspace.SafeMode ? "Off, because the project was opened in safe mode."
            : "Off. Turn it on under Modules in the Project menu.";
        var others = (workspace?.Modules.Help ?? []).Where(help => !BundledModule.Knows(help.ModuleId));
        return
        [
            .. App(keys),
            .. BundledModule.Topics.Concat(others).Select(help => new HelpPage(
                "Modules", help.Topic.Title, help.Topic.Markdown, help.ModuleId, State(help.ModuleId))),
        ];
    }

    private static IEnumerable<HelpPage> App(Keymap keys)
    {
        yield return new("Start here", "First steps", $"""
            A project holds everything about one book or paper: its text, notes, images and sources. It is a folder on your computer whose name ends in `.larik`.

            1. On the start screen, type a name and choose a template: Blank, Novel or Research paper.
            2. Press **Choose a folder and create**. Use a folder that OneDrive or Dropbox does not sync.
            3. Choose a document in the binder on the left and start writing.

            You never have to save. The line at the bottom says **Saved** once your text is safely written.

            ## The parts of the window

            - The **binder** on the left holds your documents and folders.
            - The **pages** at the top show your work in different ways: Write, Board, Overview and Read.
            - The **side panel** on the right has six tabs: Metadata, Revise, Find, Library, Modules and Settings. Rest the pointer on a picture to see its name. It shows on the Write page.
            - The **Project** menu holds backups and whatever concerns the whole project.

            Press {keys["commandSearch"]} to find a command by its name, such as New document, Back up now or Close project.
            """);
        yield return new("Start here", "Projects", """
            ## Open and close

            The start screen lists the projects you opened last. **Open a project folder** opens any other: choose its `.larik` folder. To go back to the start screen, choose **Close project** in the Project menu.

            If you close the window while a project is open, Larik opens that project again the next time it starts. The window also comes back at the size and place where you left it.

            ## Rename

            Right-click the project's name at the top, or choose **Rename project…** in the Project menu. Its folder gets the same name.

            ## Safe mode

            If a module causes trouble, close the project, turn on **Safe mode** on the start screen and open it again. All modules stay off.
            """);
        yield return new("Start here", "Keyboard shortcuts", $"""
            You can change the shortcuts in this first table in the side panel, under Settings, Shortcuts.

            | Command | Shortcut |
            | --- | --- |
            {string.Join('\n', Keymap.Commands.Select(command => $"| {UiText.Get("en", command)} | {keys[command]} |"))}

            ## Always the same

            | Command | Shortcut |
            | --- | --- |
            {string.Join('\n', Keymap.Fixed.Select(fixedKey => $"| {fixedKey.Value} | {fixedKey.Key} |"))}

            The keys with Alt, and Delete, work on the chosen item in the binder.
            """);

        yield return new("Writing", "The text", $"""
            You write plain text with Markdown marks, such as `**bold**`. The marks stay visible while you write. The eye button, **Preview**, shows the result beside your text ({keys["preview"]}).

            ## Format

            Use the buttons above the text, their shortcuts, or a right click in the text.

            | You write | You get |
            | --- | --- |
            | `# Title`, `## Title` | Headings |
            | `**bold**`, `*italic*`, `~~gone~~` | **bold**, *italic*, ~~gone~~ |
            | `- item`, `1. item` | Lists |
            | `- [ ] task` | A task |
            | `> words` | A quotation |
            | `[words](address)` | A link |
            | `:smile:` | An emoji, by its GitHub name |
            | `text[^1]` and `[^1]: note` | A footnote |
            | `*[HTML]: Hyper Text Markup Language` | An abbreviation: `HTML` is underlined, and pressing it says what it stands for |
            | `""Title""` | The title of a cited work, in italics |
            | `^^^` above and below, words after the closing `^^^` | A figure with a caption |
            | `^^ words` | A footer: small text at that place, not at the foot of each page |

            ## Emoji

            Type a colon and at least two letters, such as `:smi`, and a list of matching emoji opens. Choose with the up and down arrows and press Enter or Tab, or press a row with the mouse. Escape closes the list. Any word of a name works: `:heart` also finds `:sparkling_heart:`. The list opens in the lines and notes of an outline too.

            To look through all of them, type a colon and press {keys["emoji"]}. Page Down and Page Up go faster. The same key brings back a list you closed, and finds names that begin with a digit, such as `:100:`. This key works in the Markdown editor only.

            Your text keeps the name. The emoji itself shows in the preview, on the Read page and in Word.

            ## Links and citations as you type

            Type `[[` and part of a title, and a list of documents opens at the cursor. Type `[@` and part of a key, author or title, and your sources are listed. Choose with the up and down arrows and press Enter or Tab, or press a row with the mouse. Escape closes the list. To cite more than one, type `; @` before the closing bracket. Both work in the lines and notes of an outline too.

            ## Undo

            The arrows at the top take back your newest change, whether you typed it or changed the project. Hold the mouse over an arrow to see what it would undo.

            ## Two views

            The button with two columns shows the same document twice, so that you can read one part while you write another.
            """);
        yield return new("Writing", "Writing without distraction", $"""
            - **Focus mode** ({keys["focusMode"]}) hides everything but your text. The same key brings it back.
            - **Typewriter scrolling** ({keys["typewriter"]}) keeps the line you write at one height.
            - **Paragraph focus** ({keys["paragraphFocus"]}) dims every other paragraph.
            - **Show or hide the binder** ({keys["binder"]}) makes room for the text.

            In the side panel, Settings, Writing aids sets the height of the line. The panel button at the top hides the side panel.
            """);
        yield return new("Writing", "Metadata and private fields", """
            Metadata is what you note about a document or a paragraph without publishing it. It stands at the top of the document or above the paragraph, and it stays out of Markdown and Word exports.

            ## Details

            Under **Metadata** in the side panel, every document and folder has a synopsis, a status, a target number of words, and a switch **In the manuscript**. Turn that off to leave it out of exports and word counts.

            ## Fields

            Press the tag button above the text, or use **Add a field**. Choose whether it belongs to the document or to the paragraph at the cursor. Some names mean something to Larik:

            | Field | What it does |
            | --- | --- |
            | `title` | The title of the document |
            | `language` | The language for the spelling check |
            | `tags` | Words to find it by |
            | `word-target` | How many words it should have |

            Any other name is yours to use.
            """);
        yield return new("Writing", "Spelling", """
            Open **Revise** in the side panel and then Spelling, and press **Check spelling**. It checks the open document with the dictionaries of Windows and sends nothing anywhere.

            For each unknown word you can take a suggestion, ignore it once or everywhere, or learn it for yourself or for this project.

            Set the language of the project in the same place. A document or paragraph in another language can have a `language` field of its own. If a dictionary is missing, add that language in the settings of Windows.
            """);

        yield return new("Organizing", "The binder", """
            The binder holds three areas:

            - **Manuscript** is what you publish.
            - **Research** is for notes. Nothing in it is ever exported.
            - **Trash** keeps what you removed until you delete it for good.

            ## Add, rename and move

            Use the two buttons above the binder for a new document or folder, or press the shortcut for New document. Type its name and press Enter. Right-click an item for everything you can do with it, such as renaming.

            Drag an item to move it, or choose it and use Alt with the arrow keys: up and down change its order, left and right move it out of a folder or into the one above.

            ## Remove

            Delete moves an item to Trash. From there you can restore it, or delete it for good, which cannot be undone.
            """);
        yield return new("Organizing", "Board and Overview", """
            ## Board

            Shows the items of a folder as cards with their synopsis and status. Write in a card directly. Drag a card to change the order, and open a folder to see its own cards. **New card** adds a scene.

            ## Overview

            Shows the whole project as a table with status and word counts. Use the arrows in a row to move it, and the box to say whether it is in the manuscript. Choose a title to open it.

            With the module Scene planning, the overview can also be filtered and put in the order of the story.
            """);
        yield return new("Writing", "Outlines", """
            An outline is a document that you edit as a list in which lines hold other lines, such as acts, scenes and beats. It is for planning a story before you write it.

            ## Make one

            Press the new document button above the binder and choose **New outline**. To turn any document into an outline, or back, use the two buttons above the text on the Write page: **Edit as Markdown** and **Edit as outline**.

            The choice is kept in the document itself, as `view: outline` in the header at its top. An outline made in the Manuscript is left out of exports and word counts until you turn on **In the manuscript**.

            The keys for working in an outline are under **Outline shortcuts**.

            ## The text underneath

            The list is ordinary Markdown: `- ` lines, set further in for each level. Text that stands before the list is kept, and you see it when you edit the document as Markdown.
            """);
        yield return new("Writing", "Outline shortcuts", $"""
            ## Lines

            | Key | What it does |
            | --- | --- |
            | Enter | A new line |
            | Tab, Shift+Tab | Put the line under the one above, or take it out |
            | Alt+Up, Alt+Down | Move the line with everything under it |
            | Up, Down | Go to the line above or below |
            | Shift+Enter | Write a note under the line. Escape goes back |
            | Ctrl+Enter | Fold or open what is under the line. The triangle does the same |
            | Backspace | Removes an empty line |

            You can also drag a line by its dot or triangle, with everything under it. Let go near the top of another line to put it before, near the bottom to put it after, and in the middle to put it inside.

            ## Formatting

            These mark the words you have selected in a line or a note. With nothing selected they mark the word at the caret. Press the same key again to take the marks away.

            | Key | What it does |
            | --- | --- |
            | {keys["bold"]} | Bold |
            | {keys["italic"]} | Italic. With bold, gives both |
            | {keys["strike"]} | Strikethrough |
            | {keys["link"]} | Link |
            | {keys["code"]} | Code |

            You can also type the marks: `**bold**`, `*italic*`, `***both***`, `~~struck~~` and `[words](address)`. A line or note shows its marks while you write in it and reads formatted when you leave it.
            """);
        yield return new("Organizing", "Split and merge documents", """
            - **F7** splits the document at the cursor. What follows becomes a new document.
            - **F8** merges the next document into this one. The next one goes to Trash.

            Both are also in Revise, under Split and merge, where you can type a title for the new part. Comments and private fields go with their text.

            To cut a long document at all its headings at once, turn on the module Split by headings.
            """);
        yield return new("Organizing", "Find your way", $"""
            - **Quick open** ({keys["quickOpen"]}): type part of a title to open a document.
            - **Find in the text** ({keys["findText"]}): looks through this document or all of them. You can replace words in the open document. It starts with the words you selected, or those you looked for last, and typing replaces them.
            - **Headings** ({keys["headings"]}): jumps to a heading of this document.
            - **Go to line** ({keys["gotoLine"]}): type a number.
            - **Back** and **Forward** ({keys["back"]}, {keys["forward"]}): the places where you have been.
            - **Return to the last edit** ({keys["lastEdit"]}).
            - **Bookmark this place** ({keys["bookmark"]}): bookmarks are listed in quick open.
            - **Pin this document** ({keys["pin"]}): keeps it among the tabs above the text.

            The history stays on this computer. Settings, History has a private session that writes none down, and a button to clear it.
            """);

        yield return new("Revising", "Comments", """
            Select some text and press **F9**, or right-click and choose **Comment on the selection…**. Your comments are in the side panel under **Revise**.

            Choose a comment to go to its text. You can reply, resolve it, mark it as yours, or attach it to another place when its text is gone. Comments are private to the project and are never exported.

            For suggestions and review rounds, turn on the module Review suggestions.
            """);
        yield return new("Revising", "Drafts", """
            A draft is a named copy of a document that you can go back to. Open **Revise**, Drafts, type a name and press **Keep as draft**.

            - **Read** shows the draft.
            - **Compare** shows what differs. Tick the changes you want from the draft and press **Apply chosen changes**.
            - **Restore** puts the whole draft back.

            The text you have now is kept as a draft first, so nothing is lost.
            """);
        yield return new("Revising", "Read", """
            The **Read** page shows the whole manuscript in one piece, in the order in which it is exported. It reads like any page, and you can drag across paragraphs to select their text and copy it. To go to a paragraph's place in the text, hold Ctrl and click it, or press Ctrl+Enter while you are in it. A library image on a line of its own is shown as a picture, with its caption. A Mermaid block is shown as its diagram when the module Mermaid diagrams is on, and links are coloured. Press a web or email link to open it in your browser or mail program, or a link to a document to open that document; other kinds of address are not opened. The preview beside the editor does the same.

            Change how it looks under Settings, Text, in the side panel.
            """);

        yield return new("Library", "Images", """
            To place an image where you write, type `![` and part of its title, or press **Place an image** above the text. Choose it from the list, or choose **Add from file** at its end. Its title becomes the description for readers who cannot see it.

            Open **Library**, Images. The panel lists the images of the open document; choose one to change its description or caption. **All images** opens a page that shows every image as a picture. Search it by title, file name or tag, or show only those in this document or those not used. Choose one and press **Place** to describe it and add a caption before it is put at the cursor.

            To use part of a picture, choose it on that page and press the crop button. Drag over the part to keep, pick a shape, or type its size. Drag a side or a corner of the part to adjust it, or its inside to move it, then press **Save as a new image**. The copy holds only that part, and the original stays. Cropping a copy again starts from the original. Drawings in SVG cannot be cropped.

            Add images from a file, paste them, or drop them on the panel or the page. PNG, JPEG, WebP and SVG files up to 20 MB are taken.

            The image is copied into the project. An image that a document or a draft uses cannot be removed.
            """);
        yield return new("Library", "Sources and citations", """
            Open **Library**, Sources. The panel lists what the open document cites; choose one to see all of it. **All sources** opens a page that lists every source. There you add one by hand, import a BibTeX `.bib` or CSL-JSON file, or press **Paste BibTeX** and paste one entry or more. A key you already have is updated. If something cannot be read, nothing is taken and the message says which line. Fields Larik has no place for, such as `file`, are named and left out. By hand you give the type, the authors one to a line as Family, Given, and where it appeared, with volume, pages and DOI. For a web page or blog post, choose the type **Web page** and give its **Address** and the day you **Accessed** it, as 2026-03-05. Larik does not read the page. From BibTeX, `url` and `urldate` fill the same two.

            For a paper on arXiv, press **New source**, paste its link or identifier in **arXiv link or ID** and press **Fill from arXiv**. Larik fills in the title, authors, year, DOI, address and abstract, and suggests a key. Check them, then press **Save source**. This goes to arxiv.org with the paper's identifier and nothing else, and happens only when you press.

            Search the page by key, author, year, title or journal, sort it by author, year or key, and choose a source to see all of it and the documents that cite it. **Back to the text** closes the page.

            Press **Cite** on that page to put a citation at the cursor. In an outline, type `[@` instead. It looks like `[@hassan2025, p. 14]`. Add a page in the box first if you need one. You can also type `[@` and part of a key, author or title where you are writing, and choose the source from the list.

            To export citations, choose a citation style once: a `.csl` file. Larik formats the citations and adds the list of references when you export.
            """);
        yield return new("Library", "Links between documents", """
            Type `[[` and part of a title where you are writing, and choose the document to link to. The link still works after you rename or move the document. Press it in the preview or on the Read page to open that document.

            Open **Library**, Links to see which documents link to the open one.

            If a linked document is not part of an export, only the words of the link remain.
            """);
        yield return new("In and out", "Export", """
            ## Markdown

            Press **Export** at the top and choose **Markdown…** to write the manuscript to one Markdown file.

            ## Word

            Press **Export** at the top and choose **Word…**. To see the order and the headings first, open **Library**, Preview and Word export, press **Preview**, then **Export as Word…**.

            ## What is left out

            Research, Trash, private fields and comments are never exported, and neither is whatever is switched off with **In the manuscript**. To leave something out of just the next export, choose it in the binder and then **Leave out of the next export** in the Project menu.

            If something would be lost, such as a missing image, the export stops and says why.

            ## Editable copy

            Library, Editable copy writes one Markdown file for each document, which Larik can import again.
            """);
        yield return new("In and out", "Import Markdown", """
            Open **Library**, Import Markdown, and choose a file or a folder. You see what would be added and what is wrong with it. Nothing changes until you press **Import**. The documents go to the end of the Manuscript.

            Images on the web stay as links. Larik fetches nothing.
            """);
        yield return new("In and out", "Backups", """
            While a project is open, Larik backs it up every day it changes and keeps the last seven days. **Library**, Backups says where they are and when the last one was made.

            - **Back up now** in the Project menu makes one yourself. Those are never removed.
            - **Restore a backup…** makes a new project from a backup. The one you have is not touched.

            A backup holds everything, also private notes, comments and Trash.

            Keep a copy of your backups on another drive. If this computer breaks, the ones on it are gone too.
            """);
        yield return new("In and out", "When something goes wrong", """
            ## Not saved

            If the line at the bottom says **Not saved**, for example because the disk is full, your text is still in the window. Press **Retry saving** at the top, or choose **Save a copy of unsaved text…** in the Project menu.

            ## Check the project

            **Library**, Check the project looks for damage and changes nothing. If it finds any, **Repair into a new copy** makes a repaired project beside this one.

            ## A damaged project

            If a project does not open because it is damaged, restore a backup on the start screen.
            """);

        yield return new("Setting up", "Look and text", """
            Everything is in the side panel under **Settings**, and holds for all projects on this computer.

            - **Theme** changes the colors. You can try one before you keep it. **Follow Windows** changes with the light and dark mode of Windows.
            - **Text** sets font, size, line height and width, once for writing and once for reading, and the scale of the window.
            - **Your colors** makes a theme of your own.
            - **Language** changes the menus that are translated so far. It does not change the language of your text.
            - **Shortcuts** changes the keys. Type one such as `Ctrl+Shift+E` and press Enter.
            """);
        yield return new("Setting up", "Modules", $"""
            Modules add features that not everyone needs. All of them are off until you turn them on.

            Press {keys["modules"]}, or choose **Modules…** in the Project menu, and use the switches. The settings of a module are under its switch, and the question mark explains it. Your choice holds for this project on this computer, unless the module says that it holds for every project.

            Many modules add something to the **Modules** tab of the side panel. A module with a single button is a picture at the top: rest the pointer on it to see its name. The others have a section with their name. The picture with two switches opens the page where you turn modules on. Some modules work elsewhere, such as above the text or under Metadata; their own topic says where.

            If a module keeps failing, Larik turns it off and says so. Your text does not depend on any module.

            Every module has a topic of its own at the end of this list.
            """);
        yield return new("Setting up", "Your privacy", """
            Your project stays on this computer. Larik sends no usage data, uploads nothing and fetches nothing from the web on its own.

            Research, private fields and comments never go into an export. Backups and copies of the project do hold them, so be careful with whom you share those.
            """);
    }
}
