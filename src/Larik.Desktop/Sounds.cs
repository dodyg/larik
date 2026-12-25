using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Goo;
using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>Plays short sounds over each other. Returns at once and never fails: writing goes on without sound.</summary>
internal interface ISoundPlayer
{
    void Play(short[] samples);
}

internal sealed partial class Workspace
{
    /// <summary>Sounds longer than this, or more of them for one key, are taken as a mistake.</summary>
    private const int LongestSound = SoundContribution.Rate * 3;

    private const int MostSounds = 16;

    private static readonly IReadOnlyDictionary<TypingKey, IReadOnlyList<short[]>> Silence = new Dictionary<TypingKey, IReadOnlyList<short[]>>();

    private short[]? lastSound;
    private string? tryOut;

    /// <summary>
    /// Has the sounds of modules made ahead, and again after a change, so that no module code runs
    /// while the writer types.
    /// </summary>
    public void PrepareSounds()
    {
        if (services.Sounds is null)
        {
            return;
        }

        var ready = true;
        foreach (var sound in Modules.Sounds)
        {
            ready &= SoundsOf(sound) is not null;
        }

        if (ready && Interlocked.Exchange(ref tryOut, null) is not null)
        {
            Sound(TypingKey.Letter);
        }
    }

    public bool SoundsReady => Modules.Sounds.All(sound => SoundsOf(sound) is not null);

    private IReadOnlyDictionary<TypingKey, IReadOnlyList<short[]>>? SoundsOf(SoundContribution sound) => outputs!.Latest(
        sound, Modules.Revision, "",
        () =>
        {
            var made = new Dictionary<TypingKey, IReadOnlyList<short[]>>();
            foreach (var key in Enum.GetValues<TypingKey>())
            {
                var clips = sound.Make(key).Take(MostSounds + 1).ToList();
                if (clips.Count > MostSounds || clips.Exists(clip => clip.Length > LongestSound))
                {
                    throw new InvalidDataException();
                }

                made[key] = clips;
            }

            return made;
        },
        Silence);

    /// <summary>Sounds a key the writer pressed in the text. Pasting, moving and undoing are not typing.</summary>
    public void Typed(TextCommand command)
    {
        if (services.Sounds is null)
        {
            return;
        }

        TypingKey? key = command.Kind switch
        {
            TextCommandKind.Insert => command.Text switch
            {
                "\n" or "\r" or "\r\n" => TypingKey.Return,
                " " or "\u00A0" => TypingKey.Space,
                _ => TypingKey.Letter,
            },
            TextCommandKind.InsertTab => TypingKey.Space,
            TextCommandKind.CommitComposition => TypingKey.Letter,
            TextCommandKind.DeleteBackward or TextCommandKind.DeleteForward or TextCommandKind.DeleteWordBackward or TextCommandKind.DeleteWordForward
                => TypingKey.Delete,
            _ => null,
        };
        if (key is { } pressed)
        {
            Sound(pressed);
        }
    }

    private void Sound(TypingKey key)
    {
        foreach (var sound in Modules.Sounds)
        {
            if (SoundsOf(sound)?.GetValueOrDefault(key) is { Count: > 0 } clips)
            {
                // The same sound twice in a row is heard as a machine.
                var others = clips.Where(clip => clip != lastSound).ToList();
                services.Sounds!.Play(lastSound = others.Count > 0 ? others[Random.Shared.Next(others.Count)] : clips[0]);
            }
        }
    }

    /// <summary>Changes a setting of a module, and lets the writer hear it when the module makes sounds.</summary>
    public bool SetModule(string moduleId, string key, string value)
    {
        if (Modules.SoundsOf(moduleId).Count > 0)
        {
            tryOut = moduleId;
        }

        var set = Modules.SetSetting(moduleId, key, value);
        if (!set)
        {
            tryOut = null;
        }

        return set;
    }
}

/// <summary>
/// Plays through the Windows wave output, from a thread of its own. Each sound that has not ended has
/// its own voice and Windows mixes them. The voices are given back after a while without typing, which
/// also lets the next sound follow a change of the default speaker.
/// </summary>
internal sealed unsafe partial class WindowsSounds : ISoundPlayer
{
    private const int Voices = 12;
    private const uint Mapper = 0xFFFFFFFF;
    private const uint Done = 1;
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(3);

    private readonly BlockingCollection<short[]> waiting = new(4);
    private readonly Lazy<Thread> thread;

    public WindowsSounds() => thread = new(() =>
    {
        var started = new Thread(Run) { IsBackground = true, Name = "Typing sounds", Priority = ThreadPriority.AboveNormal };
        started.Start();
        return started;
    });

    /// <summary>How many sounds Windows took.</summary>
    public int Played { get; private set; }

    public void Play(short[] samples)
    {
        _ = thread.Value;
        // When the speaker cannot keep up, a sound that would come late is better left out.
        waiting.TryAdd(samples);
    }

    private void Run()
    {
        var voices = new List<Voice>();
        var silentUntil = DateTime.MinValue;
        while (true)
        {
            if (!waiting.TryTake(out var samples, Idle))
            {
                Close(voices);
                samples = waiting.Take();
            }

            if (DateTime.UtcNow < silentUntil || samples.Length == 0)
            {
                continue;
            }

            if (Start(voices, samples))
            {
                Played++;
            }
            else
            {
                // No speaker, or it was unplugged. The next sounds try again from the start.
                Close(voices);
                silentUntil = DateTime.UtcNow + RetryAfter;
            }
        }
    }

    private static bool Start(List<Voice> voices, short[] samples)
    {
        var voice = voices.Find(v => (Volatile.Read(ref v.Header->Flags) & Done) != 0);
        if (voice is null && voices.Count < Voices)
        {
            var format = new Format
            {
                Tag = 1, Channels = 1, Rate = SoundContribution.Rate, BytesASecond = SoundContribution.Rate * 2, BlockAlign = 2, Bits = 16,
            };
            if (waveOutOpen(out var handle, Mapper, format, 0, 0, 0) != 0)
            {
                return false;
            }

            voices.Add(voice = new(handle));
        }

        if (voice is null)
        {
            // The one that started first has faded the most.
            voice = voices[0];
            if (waveOutReset(voice.Handle) != 0)
            {
                return false;
            }
        }

        voices.Remove(voice);
        voices.Add(voice);
        var size = (uint)sizeof(Header);
        if (voice.Header->Data != null)
        {
            _ = waveOutUnprepareHeader(voice.Handle, voice.Header, size);
        }

        var bytes = (nuint)samples.Length * sizeof(short);
        var data = NativeMemory.Realloc(voice.Header->Data, bytes);
        samples.CopyTo(new Span<short>(data, samples.Length));
        *voice.Header = new() { Data = data, Length = (uint)bytes };
        return waveOutPrepareHeader(voice.Handle, voice.Header, size) == 0 && waveOutWrite(voice.Handle, voice.Header, size) == 0;
    }

    private static void Close(List<Voice> voices)
    {
        foreach (var voice in voices)
        {
            _ = waveOutReset(voice.Handle);
            _ = waveOutUnprepareHeader(voice.Handle, voice.Header, (uint)sizeof(Header));
            if (waveOutClose(voice.Handle) == 0)
            {
                NativeMemory.Free(voice.Header->Data);
                NativeMemory.Free(voice.Header);
            }
        }

        voices.Clear();
    }

    private sealed class Voice(nint handle)
    {
        public nint Handle { get; } = handle;

        /// <summary>Not moved or freed while Windows may write to it.</summary>
        public Header* Header { get; } = (Header*)NativeMemory.AllocZeroed((nuint)sizeof(Header));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public void* Data;
        public uint Length;
        public uint Recorded;
        public nuint User;
        public uint Flags;
        public uint Loops;
        public nint Next;
        public nuint Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Format
    {
        public ushort Tag;
        public ushort Channels;
        public uint Rate;
        public uint BytesASecond;
        public ushort BlockAlign;
        public ushort Bits;
        public ushort Extra;
    }

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutOpen(out nint handle, uint device, in Format format, nint callback, nint context, uint flags);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutPrepareHeader(nint handle, Header* header, uint size);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutWrite(nint handle, Header* header, uint size);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutUnprepareHeader(nint handle, Header* header, uint size);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutReset(nint handle);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutClose(nint handle);
}
