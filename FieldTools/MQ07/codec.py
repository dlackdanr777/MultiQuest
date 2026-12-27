"""Offline codec smoke. No network or WPF. Invoke with the current VirtualChecks.dll."""
from pathlib import Path
import argparse
import os
import subprocess
import tempfile

def render(ff, folder):
    out=folder/"test.h264"
    raw=folder/"input.rgb"
    rgb=folder/"test.rgb"
    base=[ff,"-nostdin","-v","error","-n"]
    width,height,frames=800,448,40
    white=bytes([255])*(width*height*3)
    black=bytes(width*height*3)
    with raw.open("wb") as stream:
        for frame in range(frames):
            stream.write(black if 8<=frame<32 else white)
    subprocess.run(base+["-f","rawvideo","-pix_fmt","rgb24","-s",f"{width}x{height}",
        "-r","8","-i",str(raw),"-c:v","libx264","-preset","ultrafast","-threads","1",
        "-pix_fmt","yuv420p","-f","h264",str(out)],check=True,timeout=40)
    subprocess.run(base+["-r","8","-i",str(out),"-vf","scale=96:54","-pix_fmt","rgb24","-f","rawvideo",str(rgb)],
                   timeout=40,check=True)
    if rgb.stat().st_size!=40*96*54*3:raise ValueError("missing RGB frames")
    return rgb

if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("dll",type=Path)
    p.add_argument("--ffmpeg",default=os.environ.get("MQ_LOCAL_VIDEO_FFMPEG") or "ffmpeg")
    a=p.parse_args()
    if not a.dll.is_file() or a.dll.name!="VirtualChecks.dll":p.error("build VirtualChecks first")
    with tempfile.TemporaryDirectory(prefix="MQ07-Codec-") as d:
        src=render(a.ffmpeg,Path(d))
        r=subprocess.run(["dotnet",str(a.dll.resolve()),"--rgb",str(src)],capture_output=True,
                         encoding="utf8",errors="replace",timeout=40)
        if r.returncode or r.stdout.strip()!="CODEC PASS frames=40 dark=24 bright=16":
            raise ValueError("codec evidence missing: "+r.stderr[:300])
        print(r.stdout.strip())
