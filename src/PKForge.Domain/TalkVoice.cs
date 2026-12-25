namespace PKForge.Domain;

/// <summary>One beat of a voice: how fast the sound is played (which sets how high it is), and how loud.</summary>
public readonly record struct TalkBeat(float Rate, float Volume);

/// <summary>Whose voice it is: how high it speaks, in semitones from the sound as it was made.</summary>
public readonly record struct TalkVoice(float Height)
{
    private const float Furthest = 6;

    /// <summary>The app's own voice, when nobody in particular speaks.</summary>
    public static TalkVoice Narrator => new(0);

    /// <summary>
    /// A Pokémon's: the bigger, the deeper. Two species of one size are still told apart, and a
    /// species always has the same voice. The heart it speaks with moves it a little.
    /// </summary>
    public static TalkVoice Of(int species, double? metres, string? emotion = null)
    {
        var size = metres is > 0 and var tall ? -4.5 * Math.Log2(tall) : 0;
        var own = (species * 7 % 5 - 2) * 0.6;
        var mood = emotion switch { "Joyous" or "Inspired" => 1.5, "Surprised" => 1.2, "Happy" => .7, "Worried" or "Pain" => -.8, "Sigh" => -1, "Angry" => -1.2, "Sad" or "Crying" or "Teary-Eyed" => -1.5, _ => 0 };
        return new((float)(Math.Clamp(size + own, -Furthest, Furthest) + mood));
    }
}

/// <summary>
/// A line being said while it is written: one short sound goes round and round for as long as
/// letters come. The vowels make its tune, so the same words always sing the same. The writing
/// and the voice take their breath together at commas and full stops, and a question goes up at its end.
/// </summary>
public sealed class Talk
{
    /// <summary>How long a letter takes to be written.</summary>
    public const int LetterMs = 24;
    /// <summary>How long the sound lasts at its own height.</summary>
    private const float SoundMs = 61;
    /// <summary>More letters than this at once: the player asked for the whole line, nobody says it.</summary>
    private const int Skipped = 12;

    /// <summary>The furthest a tune goes up and down, in semitones.</summary>
    private const float Up = 10.7f, Down = 5.2f, Octave = 12;

    private readonly string text;
    private readonly TalkVoice voice;
    // When each letter is there, from the start of the line.
    private readonly int[] _when;
    private int _said;
    private long _free;

    public Talk(string line, TalkVoice speaker)
    {
        (text, voice) = (line, speaker);
        _when = new int[line.Length];
        var at = 0;
        for (var i = 0; i < line.Length; i++)
        {
            _when[i] = at += LetterMs;
            at += Breath(i);
        }
    }

    public string Text => text;

    /// <summary>How long the whole line takes.</summary>
    public int LengthMs => _when.Length == 0 ? 0 : _when[^1];

    /// <summary>How many letters are written after so long.</summary>
    public int Written(long elapsed)
    {
        var at = Array.BinarySearch(_when, (int)Math.Clamp(elapsed, 0, int.MaxValue));
        return at < 0 ? ~at : at + 1;
    }

    /// <summary>What is heard now that <paramref name="shown"/> letters are written; null for nothing new.</summary>
    public TalkBeat? At(int shown, long now)
    {
        shown = Math.Min(shown, text.Length);
        var (from, last) = (_said, shown - 1);
        if (shown <= from) return null;
        _said = shown;
        if (shown - from > Skipped) return null;
        if (now < _free || !char.IsLetterOrDigit(text[last])) return null;
        var opens = last == 0 || !char.IsLetterOrDigit(text[last - 1]) || from == 0;
        // A very high or very deep voice sings in the room it has left.
        var tune = Tune(last);
        tune *= Math.Min(1, tune > 0 ? (Octave - voice.Height) / Up : (Octave + voice.Height) / Down);
        var rate = Math.Clamp(MathF.Pow(2, (voice.Height + tune) / Octave), .5f, 2);
        // The next one starts as this one ends: they never pile up.
        _free = now + (long)Math.Max(48, SoundMs / rate);
        return new(rate, opens ? 1 : .82f);
    }

    private int Breath(int i)
    {
        if (InName(i)) return 0;
        // The dot of "3.5" or a run of dots is not the end of a sentence each time.
        var ends = i + 1 >= text.Length || char.IsWhiteSpace(text[i + 1]) || text[i + 1] is '"' or '”' or ')';
        return text[i] switch
        {
            '.' or '!' or '?' or '…' when ends => 170,
            ',' or ';' or ':' when ends => 80,
            '\n' => 120,
            _ => 0,
        };
    }

    /// <summary>The dot of "Mr. Mime" or "Mime Jr." belongs to the name.</summary>
    private bool InName(int i) => text[i] == '.' && i >= 2 && text[i - 1] == 'r' && text[i - 2] is 'M' or 'J' && (i == 2 || !char.IsLetter(text[i - 3]));

    private bool Stops(int i) => text[i] is '.' or '!' or '?' or '\n' && !InName(i);

    private float Tune(int i)
    {
        var step = Vowel(i) switch { 'a' => 0f, 'e' => 2, 'i' => 4.5f, 'o' => -2.5f, 'u' => -4, 'y' => 3, var other => other % 5 - 2 };
        var (start, end) = Sentence(i);
        var along = (i - start) / (float)Math.Max(1, end - start);
        // A sentence starts a little high and comes down; a question goes up at its end.
        step += 1.2f - 2.4f * along;
        if (end < text.Length && text[end] == '?' && end - i <= 9) step += (10 - (end - i)) * .55f;
        if (end < text.Length && text[end] == '!') step += 1.2f;
        return step;
    }

    /// <summary>The vowel the letter is said with: the one just before it in its word, or the next one.</summary>
    private char Vowel(int i)
    {
        for (var at = i; at >= 0 && char.IsLetterOrDigit(text[at]); at--) if (Plain(text[at]) is { } vowel) return vowel;
        for (var at = i + 1; at < text.Length && char.IsLetterOrDigit(text[at]); at++) if (Plain(text[at]) is { } vowel) return vowel;
        return char.ToLowerInvariant(text[i]);
    }

    private static char? Plain(char letter) => char.ToLowerInvariant(letter) switch
    {
        'a' or 'à' or 'â' or 'ä' => 'a',
        'e' or 'é' or 'è' or 'ê' or 'ë' => 'e',
        'i' or 'î' or 'ï' => 'i',
        'o' or 'ô' or 'ö' => 'o',
        'u' or 'ù' or 'û' or 'ü' => 'u',
        'y' => 'y',
        _ => null,
    };

    private (int Start, int End) Sentence(int i)
    {
        var (start, end) = (i, i);
        while (start > 0 && !Stops(start - 1)) start--;
        while (end < text.Length && !Stops(end)) end++;
        return (start, end);
    }
}
