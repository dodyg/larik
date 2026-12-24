using Larik.Verifier;
using Microsoft.Data.Sqlite;

if (args is not [var project])
{
    Console.Error.WriteLine("usage: Larik.Verifier <project-directory>");
    return 2;
}

try
{
    var report = Verification.Run(project);
    foreach (var document in report.Documents)
    {
        Console.WriteLine($"document {document.NodeId:D} {document.Sha256}");
    }

    foreach (var fault in report.Faults)
    {
        Console.WriteLine($"fault {fault}");
    }

    Console.WriteLine($"{report.Documents.Count} documents, {report.Faults.Count} faults");
    return report.Faults.Count == 0 ? 0 : 1;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException
                                  or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
{
    Console.Error.WriteLine($"The project could not be inspected: {error.Message}");
    return 2;
}
