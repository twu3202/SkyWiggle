using System;

namespace Wiggle {
// One instance per utterance. Candidate is a revocable *level* for preparing
// editable drafts only. Neither silence nor Score authorizes any action.
internal sealed class Quiet {
    public int SilenceMs { get; private set; }
    public bool Started { get; private set; }
    public int VoiceMs { get; private set; }
    public bool Candidate { get { return Started && SilenceMs >= 20; } }
    // Monotone pause strength while quiet, not an endpoint probability.
    public double Score { get { return Started ? SilenceMs / (SilenceMs + 20.0) : 0; } }

    // Bounded rolling RMS distribution, six bins/octave over four seconds.
    readonly int[] counts = new int[92];
    readonly int[] recent = new int[800];
    int cursor, size, run, smooth;
    double previousSum, previousSquare;
    bool havePrevious;

    double Level(int rank) {
        int i = 0;
        while (i < 91 && rank >= counts[i]) rank -= counts[i++];
        return Math.Pow(2, (i + .5) / 6) - 1;
    }

    // Exactly one 5 ms hop of little-endian signed PCM16, 16 kHz mono.
    public void Push(byte[] pcm, int offset) {
        if (pcm == null || offset < 0 || offset > pcm.Length - 160)
            throw new ArgumentException("Expected 160 bytes at offset");
        double sum = 0, square = 0, diff = 0, last = 0;
        for (int i = offset; i < offset + 160; i += 2) {
            double v = unchecked((short)(pcm[i] | (pcm[i+1] << 8)));
            sum += v;
            square += v * v;
            if (i > offset) diff += (v - last) * (v - last);
            last = v;
        }
        // Causal 10 ms DC-removed RMS. No allocation on the audio path.
        double mean = (sum + previousSum) / 160;
        double power = Math.Max(0.0, (square + previousSquare) / 160 - mean * mean);
        previousSum = sum;
        previousSquare = square;
        if (!havePrevious) { havePrevious = true; return; }
        double rms = Math.Sqrt(power);
        int bin = (int)(Math.Log(1 + rms) * 8.65617024533378);
        if (size == 800) counts[recent[cursor]]--;
        else size++;
        recent[cursor] = bin;
        cursor = (cursor + 1) % 800;
        counts[bin]++;
        double floor = Level((size - 1) / 10);
        double high = Level((size - 1) * 95 / 100);

        // Before a noise-only lead-in is available, permit a sustained,
        // correlated onset. Require some smooth frames to reject hiss/clicks.
        bool correlated = diff < .9 * (square - sum * sum / 80);
        double threshold = Math.Max(12.0, Math.Max(2.5 * floor, .025 * high));
        bool active = rms >= threshold || (floor > high * .4 && correlated && rms >= 80);
        if (!Started) {
            run = active ? run + 1 : 0;
            smooth = active ? smooth + (correlated ? 1 : 0) : 0;
            if (run < 8 || smooth < 3) return;
            Started = true;
            VoiceMs = run * 5;
        } else if (active) {
            VoiceMs += 5;
            SilenceMs = 0;
        } else {
            SilenceMs += 5;
        }
    }
}
}
