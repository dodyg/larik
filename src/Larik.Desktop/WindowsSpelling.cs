using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Larik.Editor;

namespace Larik.Desktop;

/// <summary>
/// The spell checker that comes with Windows, one per installed language. It works on this computer.
/// Larik keeps its own word lists and never adds to the Windows ones.
/// </summary>
internal static partial class WindowsSpelling
{
    private static readonly Dictionary<string, IWordChecker?> Known = new(StringComparer.OrdinalIgnoreCase);

    public static IWordChecker? For(string language)
    {
        lock (Known)
        {
            if (!Known.TryGetValue(language, out var checker))
            {
                Known[language] = checker = Create(language);
            }

            return checker;
        }
    }

    private static IWordChecker? Create(string language)
    {
        try
        {
            var factoryClass = new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC");
            var factoryId = typeof(ISpellCheckerFactory).GUID;
            if (CoCreateInstance(in factoryClass, 0, 1, in factoryId, out var pointer) < 0)
            {
                return null;
            }

            var factory = (ISpellCheckerFactory)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(
                pointer, CreateObjectFlags.None);
            Marshal.Release(pointer);
            return factory.IsSupported(language) != 0 ? new Checker(factory.CreateSpellChecker(language)) : null;
        }
        catch (COMException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private sealed class Checker(ISpellChecker inner) : IWordChecker
    {
        public bool Knows(string word) => inner.Check(word).Next() is null;

        public IReadOnlyList<string> Suggest(string word)
        {
            var found = new List<string>();
            var list = inner.Suggest(word);
            while (found.Count < 8 && list.Next(1, out var text, out var fetched) == 0 && fetched == 1)
            {
                found.Add(Marshal.PtrToStringUni(text)!);
                Marshal.FreeCoTaskMem(text);
            }

            return found;
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint instance);

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("8E018A9D-2415-4677-BF08-794EA61F94BB")]
    internal partial interface ISpellCheckerFactory
    {
        nint GetSupportedLanguages();

        int IsSupported(string languageTag);

        ISpellChecker CreateSpellChecker(string languageTag);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B")]
    internal partial interface ISpellChecker
    {
        nint GetLanguageTag();

        IEnumSpellingError Check(string text);

        IEnumWords Suggest(string word);
    }

    [GeneratedComInterface]
    [Guid("803E3BD4-2828-4410-8290-418D1D73C762")]
    internal partial interface IEnumSpellingError
    {
        /// <summary>The next error, or null after the last one.</summary>
        ISpellingError? Next();
    }

    [GeneratedComInterface]
    [Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3")]
    internal partial interface ISpellingError
    {
        uint GetStartIndex();
    }

    [GeneratedComInterface]
    [Guid("00000101-0000-0000-C000-000000000046")]
    internal partial interface IEnumWords
    {
        [PreserveSig]
        int Next(uint count, out nint text, out uint fetched);
    }
}
