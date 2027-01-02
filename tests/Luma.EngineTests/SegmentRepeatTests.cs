using System.Diagnostics;
using Luma.Core;

internal static class SegmentRepeatTests
{
    internal static async Task Run(string video, string audio, string picture)
    {
        await using var player = new MpvPlayer(0, headless: true);
        string? error = null;
        int ended = 0;
        player.Error += message => error = message;
        player.PlaybackEnded += () => ended++;

        void Check(bool result, string detail)
        {
            if (!result || error != null)
                throw new InvalidOperationException($"A-B {detail}: {error} at {player.Position}, " +
                    $"A={player.Segment.A} B={player.Segment.B}, paused={player.Paused}, ended={ended}");
        }

        void Wait(Func<bool> done, string detail)
        {
            var elapsed = Stopwatch.StartNew();
            do
            {
                player.Poll();
                Check(elapsed.Elapsed < TimeSpan.FromSeconds(10), detail);
                if (done()) return;
                Thread.Sleep(10);
            } while (true);
        }

        void PauseAt(double target)
        {
            player.SetPaused(true);
            player.Seek(target);
            Wait(() => player.Paused && Math.Abs(player.Position - target) < .12, $"seek to {target}");
        }

        Check(!player.Segment.MarkStart(), "idle");
        player.Load(video);
        Wait(() => player.Segment.Available && player.Chapters.Count == 2, "video");
        var loop = player.Segment;
        PauseAt(1);
        Check(loop.MarkStart() && !loop.Active && !loop.MarkEnd(), "pending A");
        PauseAt(.5);
        Check(!loop.MarkEnd(), "reversed marks");
        PauseAt(1.2);
        Check(!loop.MarkEnd(), "too short");
        PauseAt(2);
        Check(loop.MarkEnd() && loop.Active, "activate");
        Wait(() => player.Paused && Math.Abs(player.Position - loop.A!.Value) < .12, "pause preserved");
        player.SetPaused(false);
        Wait(() => player.Position > 1.65, "reach B");
        Wait(() => player.Position is > .85 and < 1.35 && !player.Paused, "wrap to A");
        Check(ended == 0 && loop.Active, "native wrap without queue advance");
        Console.WriteLine("PASS mpv A-B repeat validates marks, preserves pause and wraps without EOF");

        PauseAt(1.5);
        Check(loop.Active && loop.Clear() && loop.A == null && loop.B == null, "seek inside then clear");
        player.SetPaused(false);
        Wait(() => player.Position > 2.2, "play past former B");
        player.SetPaused(true);
        player.Seek(3.25);
        Check(loop.MarkStart() && loop.A == 3.25, "mark A before the seek completes");
        player.Seek(4.75);
        Check(loop.MarkEnd() && loop.B == 4.75, "mark B before the seek completes");
        Wait(() => player.Paused && Math.Abs(player.Position - 3.25) < .12, "return after quick marks");
        Check(loop.Clear(), "clear quick marks");
        Console.WriteLine("PASS immediate A-B marks use requested timestamps");
        PauseAt(.5);
        Check(loop.MarkStart(), "new A");
        PauseAt(1.5);
        Check(loop.MarkEnd(), "new B");
        player.GoToChapter(player.Chapters[1]);
        Wait(() => player.Chapter == 1 && player.Paused, "chapter");
        Check(!loop.Active && loop.A == null, "outside chapter cancels repeat");
        Console.WriteLine("PASS explicit clear and chapter navigation release A-B repeat");

        PauseAt(.5);
        Check(loop.MarkStart(), "replacement A");
        PauseAt(1.5);
        Check(loop.MarkEnd(), "replacement B");
        player.Load(audio);
        Wait(() => player.Segment.Available && player.Position > 1.8, "audio plays past previous B");
        Check(!loop.Current && !loop.MarkStart() && !loop.Clear() && player.Segment.A == null, "stale actions");
        var music = player.Segment;
        PauseAt(1);
        Check(music.MarkStart(), "audio A");
        PauseAt(2);
        Check(music.MarkEnd(), "audio B");
        Wait(() => player.Paused && Math.Abs(player.Position - 1) < .12, "audio return to A");
        player.SetSpeed(2);
        player.SetPaused(false);
        var playback = Stopwatch.StartNew();
        bool heardTail = false;
        while (playback.Elapsed < TimeSpan.FromSeconds(1.6))
        {
            player.Poll();
            Check(player.Position is >= .98 and <= 2.02, "buffered audio clock stays within A-B");
            heardTail |= player.Position > 1.6;
            Thread.Sleep(15);
        }
        Check(heardTail && !player.Ended && music.Active, "audio loop at double speed");
        Console.WriteLine("PASS gapless audio readout stays in range at double speed");
        player.SetSpeed(1);
        PauseAt(3);
        Check(!music.Active && music.A == null, "outside seek");
        player.Load(picture);
        Wait(() => player.IsStillImage, "picture");
        Check(!player.Segment.Available && !player.Segment.MarkStart(), "still picture");
        Console.WriteLine("PASS A-B repeat supports music, ignores pictures and resets between files");
    }
}
