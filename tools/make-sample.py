"""Build a 24-second MKV for testing audio, subtitle and chapter selection."""
from pathlib import Path
from subprocess import run
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "artifacts" / "Luma-test.mkv"


def signal(channels):
    # A quiet 440 Hz test tone with a 20 ms attack/release, 80 Hz on the LFE channel.
    def wave(i):
        period = 2 * channels
        phase = f"mod(t,{period})-{2*i}"
        frequency = 80 if i == 3 else 440
        return (f"0.04*sin(2*PI*{frequency}*t)*"
                f"clip(min(({phase})*50,(1.4-({phase}))*50),0,1)")
    layout = "stereo" if channels == 2 else "5.1(side)"
    return f"aevalsrc='{'|'.join(map(wave, range(channels)))}':s=48000:d=24:c={layout}"


def subtitles(path, surround, stereo, surround_label):
    cues = []
    for n in range(12):
        start, end = 2 * n, 2 * n + 2
        cues.append(f"{n+1}\n00:00:{start:02},000 --> 00:00:{end:02},000\n"
                    f"FLAC   ·   {stereo[n%2]}          {surround_label}   ·   {surround[n%6]}\n\n")
    path.write_text("".join(cues), encoding="utf-8")


if __name__ == "__main__":
    OUTPUT.parent.mkdir(exist_ok=True)
    with TemporaryDirectory() as directory:
        zh = Path(directory) / "zh.srt"
        en = Path(directory) / "en.srt"
        subtitles(zh, ["左前", "右前", "中置", "低频", "左环绕", "右环绕"], ["左声道", "右声道"], "AC-3")
        subtitles(en, ["FL", "FR", "Center", "LFE", "Side L", "Side R"], ["Left", "Right"], "AC-3")
        chapters = Path(directory) / "chapters.ffmeta"
        labels = ["Front left and right", "Center and LFE", "Surround left and right"]
        chapters.write_text(";FFMETADATA1\n" + "".join(
            f"[CHAPTER]\nTIMEBASE=1/1000\nSTART={n*4000}\nEND={(n+1)*4000}\ntitle={title}\n"
            for n, title in enumerate(labels + ["Repeat · " + name for name in labels])
        ), encoding="utf-8")
        run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y",
             "-loop", "1", "-framerate", "24", "-i", ROOT / "src/LumaPlayer/Assets/Lake.png",
             "-f", "lavfi", "-i", signal(2), "-f", "lavfi", "-i", signal(6), "-i", zh, "-i", en,
             "-f", "ffmetadata", "-i", chapters, "-map_chapters", "5",
             "-filter_complex", "[0:v]scale=-2:720,crop=1280:720,setsar=1,format=yuv420p[bg];"
             "color=c=0xD5BEFF:s=1280x6:r=24[bar];[bg][bar]overlay=x='-1280+1280*t/24':y=714[v]",
             "-map", "[v]", "-map", "1:a", "-map", "2:a", "-map", "3:s", "-map", "4:s",
             "-c:v", "libx264", "-threads", "4", "-preset", "veryfast", "-crf", "18", "-g", "48",
             "-c:a:0", "flac", "-sample_fmt:a:0", "s16", "-c:a:1", "ac3", "-b:a:1", "384k",
             "-c:s", "srt", "-metadata:s:s:0", "language=zho", "-metadata:s:s:1", "language=eng",
             "-metadata:s:a:0", "title=Stereo · Left and right", "-metadata:s:a:1", "title=5.1 surround",
             "-metadata:s:s:0", "title=中文声道提示", "-metadata:s:s:1", "title=English channel guide",
             "-disposition:s:0", "default", "-t", "24", OUTPUT], check=True)
