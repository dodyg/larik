# Opens a synthetic export in Microsoft Word, read-only and hidden, and prints what Word sees.
# Usage: pwsh evidence/R05/open-in-word.ps1 -Path <export.docx>
param([Parameter(Mandatory)][string]$Path)

$word = New-Object -ComObject Word.Application
try {
    $word.Visible = $false
    $word.DisplayAlerts = 0
    # FileName, ConfirmConversions, ReadOnly, AddToRecentFiles
    $document = $word.Documents.Open((Resolve-Path $Path).Path, $false, $true, $false)
    try {
        "Word $($word.Version), build $($word.Build)"
        "Paragraphs: $($document.Paragraphs.Count)"
        foreach ($paragraph in $document.Paragraphs) {
            "  [$($paragraph.Style.NameLocal)] $($paragraph.Range.Text.TrimEnd())"
        }
        "Footnotes: $($document.Footnotes.Count)"
        foreach ($note in $document.Footnotes) { "  $($note.Range.Text.TrimEnd())" }
        "Inline images: $($document.InlineShapes.Count)"
        foreach ($shape in $document.InlineShapes) { "  $([int]$shape.Width)x$([int]$shape.Height) pt: $($shape.AlternativeText)" }
        "Hyperlinks: $($document.Hyperlinks.Count)"
        foreach ($link in $document.Hyperlinks) { "  $($link.Address)" }
        # The package carries no properties part, so there is no author or title to leak.
        $zip = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path $Path).Path)
        "Parts: $(($zip.Entries.FullName | Sort-Object) -join ', ')"
        $zip.Dispose()
    }
    finally {
        $document.Close($false)
    }
}
finally {
    $word.Quit($false)
    [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($word)
}
