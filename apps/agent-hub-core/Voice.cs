using System.Text;

namespace LocalMind.AgentHub.Core;

public enum MicAccess { Granted, Denied, Unavailable }

/// <summary>Where audio comes from while the owner holds push-to-talk. A real capture device is platform code; the fixture and the refusals below stand in for it in checks.</summary>
public interface IMicrophone
{
    MicAccess Access { get; }
    string AccessNote { get; }
    /// <summary>Records until <paramref name="released"/> completes, and returns WAV bytes. <paramref name="cancel"/> abandons the clip.</summary>
    Task<byte[]> RecordUntilAsync(Task released, CancellationToken cancel);
}

public interface ITranscriber { Task<string> TranscribeAsync(byte[] wav, CancellationToken ct); }

/// <summary>This build has no capture code. Push-to-talk says so instead of pretending to listen.</summary>
public sealed class NoMicrophone : IMicrophone
{
    public MicAccess Access => MicAccess.Unavailable;
    public string AccessNote => "This build of Agent Hub cannot capture audio from a microphone yet. Type the message, or start the app with a recorded audio file for a check. Nothing was recorded.";
    public Task<byte[]> RecordUntilAsync(Task released, CancellationToken cancel) => throw new InvalidOperationException(AccessNote);
}

public sealed class DeniedMicrophone : IMicrophone
{
    public MicAccess Access => MicAccess.Denied;
    public string AccessNote => "Microphone access is turned off for Agent Hub. Allow it in your system's privacy settings, then try again. Nothing was recorded, and what you typed is unchanged.";
    public Task<byte[]> RecordUntilAsync(Task released, CancellationToken cancel) => throw new InvalidOperationException(AccessNote);
}

/// <summary>Plays back a recorded or synthetic clip as if the owner had spoken it.</summary>
public sealed class FixtureMicrophone(byte[] clip) : IMicrophone
{
    public MicAccess Access => MicAccess.Granted;
    public string AccessNote => "Using a recorded audio file instead of a live microphone.";
    public async Task<byte[]> RecordUntilAsync(Task released, CancellationToken cancel)
    {
        await released.WaitAsync(cancel);
        return clip;
    }
}

public static class Wav
{
    /// <summary>A 16 kHz mono 16-bit PCM clip of a steady tone, so a check has real, valid audio without a person speaking.</summary>
    public static byte[] Tone(double seconds, double hz = 440)
    {
        int n = (int)(16000 * seconds); using var ms = new MemoryStream(); using var w = new BinaryWriter(ms, Encoding.ASCII, true);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2);
        for (int i = 0; i < n; i++) w.Write((short)(Math.Sin(2 * Math.PI * hz * i / 16000) * 8000));
        return ms.ToArray();
    }

    /// <summary>Seconds of audio if these bytes are a PCM WAV file; null if they are not one.</summary>
    public static double? Seconds(byte[] b)
    {
        if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE") return null;
        int rate = BitConverter.ToInt32(b, 24), bytes = BitConverter.ToInt32(b, 40); short ch = BitConverter.ToInt16(b, 22), bits = BitConverter.ToInt16(b, 34);
        return rate <= 0 || ch <= 0 || bits <= 0 || bytes <= 0 ? null : bytes / (double)(rate * ch * bits / 8);
    }
}

/// <summary>Checks the clip is real audio, then returns the transcript the check scripted for it. It never invents words for audio it was not given.</summary>
public sealed class ScriptedTranscriber(string transcript, int delayMs = 0) : ITranscriber
{
    public int Calls { get; private set; }
    public async Task<string> TranscribeAsync(byte[] wav, CancellationToken ct)
    {
        Calls++;
        if (Wav.Seconds(wav) is not > 0.05) throw new InvalidOperationException("That recording is empty or not audio Agent Hub can read.");
        if (delayMs > 0) await Task.Delay(delayMs, ct); // lets a check or a launch option make transcription slow
        return transcript;
    }
}
