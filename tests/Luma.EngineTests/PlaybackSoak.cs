using System.Diagnostics;
using Luma.Core;

// Optional long run on one libmpv instance with real decoders and no audio
// or display output. Exercise a new set of observations on every reload.
internal static class PlaybackSoak
{
    internal static async Task Run(string sample, TimeSpan length)
    {
        if (!File.Exists(sample)) throw new FileNotFoundException("Run tools/make-sample.py first.", sample);
        await using var p = new MpvPlayer(0, headless: true);
        var clock = Stopwatch.StartNew();
        int cycles = 0, ended = 0;
        p.PlaybackEnded += () => ended++;
        p.Error += message => throw new InvalidOperationException(message);

        void Wait(string name, Func<bool> ready)
        {
            var deadline = clock.Elapsed + TimeSpan.FromSeconds(12);
            do
            {
                p.Poll();
                if (ready()) return;
                Thread.Sleep(20);
            } while (clock.Elapsed < deadline);
            throw new TimeoutException($"Cycle {cycles + 1}, {name}, {p.Position}/{p.Duration}, " +
                $"paused={p.Paused}, EOF={p.Ended}, end count={ended}, A={p.Segment.A}, B={p.Segment.B}");
        }

        while (clock.Elapsed < length)
        {
            p.Load(sample);
            Wait("reload", () => p.CanStepFrame && p.Position > .1 && p.Chapters.Count == 6 &&
                p.Tracks.Count >= 4 && p.Segment.A == null);
            var audio = p.Tracks.Where(t => t.Type == "audio").ElementAt(cycles % 2);
            var captions = p.Tracks.Where(t => t.Type == "sub").ElementAt(cycles % 2);
            p.SetAudioTrack(audio.Id);
            p.SetSubtitleTrack(captions.Id);
            p.SetPaused(true);
            Wait("tracks", () => p.Paused && p.AudioTrackId == audio.Id && p.SubtitleTrackId == captions.Id);
            for (int i = 0; i < 8; i++) p.PreviewSeek(1 + (cycles + 7 * i) % 21);
            p.Seek(4);
            Wait("exact seek", () => Math.Abs(p.Position - 4) < .08);
            double position = p.Position;
            p.StepFrame(false);
            Wait("next frame", () => p.Paused && Math.Abs(p.Position - position - 1d / 24) < .01);
            p.StepFrame(true);
            Wait("previous frame", () => p.Paused && Math.Abs(p.Position - position) < .025);
            for (int i = 0; i < 4; i++) p.StepFrame(false);
            p.StepFrame(true);
            Wait("rapid forward", () => p.Paused && !p.FrameStepsPending &&
                Math.Abs(p.Position - position - 3d / 24) < .015);
            for (int i = 0; i < 3; i++) p.StepFrame(true);
            Wait("rapid backward", () => p.Paused && !p.FrameStepsPending &&
                Math.Abs(p.Position - position) < .015);
            var segment = p.Segment;
            if (!segment.MarkStart()) throw new InvalidOperationException("Failed to set A");
            p.Seek(8);
            Wait("seek to B", () => Math.Abs(p.Position - 8) < .08);
            if (!segment.MarkEnd()) throw new InvalidOperationException("Failed to set B");
            Wait("return to A", () => p.Position is > 3.8 and < 4.2 && p.Paused);
            p.SetPaused(false);
            Wait("pass midpoint", () => p.Position > 6);
            Wait("native wrap", () => p.Position is > 3.8 and < 5 && !p.Paused && segment.Active);
            p.GoToChapter(p.Chapters[3]);
            Wait("leave segment", () => p.Chapter == 3 && segment.A == null);
            p.Seek(p.Duration - .35);
            Wait("end", () => p.Ended && p.Paused && ended == cycles + 1);
            p.Seek(12);
            p.TogglePause();
            Wait("resume away from EOF", () => !p.Ended && !p.Paused && p.Position is > 12.1 and < 13);
            p.Stop();
            if (segment.Current || p.CanSeek) throw new InvalidOperationException("Stale file after stop");
            cycles++;
            if (cycles == 1 || cycles % 10 == 0)
                Console.WriteLine($"{clock.Elapsed:g}  cycles={cycles}  working set={Environment.WorkingSet / 1048576} MiB");
        }
        await p.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
        Console.WriteLine($"PASS playback soak {clock.Elapsed:g}  cycles={cycles}  end events={ended}");
    }
}
