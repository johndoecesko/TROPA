"""Prepare the Windows x64 bundle from a clean bin directory and pinned official releases."""
import hashlib
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import zipfile

assets = [
    ("XTLS/Xray-core", "v26.12.22", "Xray-windows-64.zip",
     "911102b2e68f91e38c44a54081657c25c586a1f4119a809b68e24c2e382a369d", "xray/xray.exe"),
    ("MetaCubeX/mihomo", "v1.19.36", "mihomo-windows-amd64-v1-v1.19.36.zip",
     "a8d1ed596cf647bcc6075a4b277c75b5a11335e4c8d894efc3d663c412f99da1", "mihomo/mihomo.exe"),
    ("SagerNet/sing-box", "v1.14.11", "sing-box-1.14.11-windows-amd64.zip",
     "8cccfc8e6c8f1fe5c52095f62140b86c0b507a94b94010db4281b7dec7c27405", "sing_box/sing-box.exe"),
]


def prepare(base, target):
    with tempfile.TemporaryDirectory(dir=target.parent) as tmp:
        stage = Path(tmp) / "bin"
        shutil.copytree(base, stage)
        for repo, tag, name, digest, dest in assets:
            archive = Path(tmp) / name
            subprocess.run(["gh", "release", "download", tag, "-R", repo, "-p", name, "-D", tmp], check=True)
            if hashlib.sha256(archive.read_bytes()).hexdigest() != digest:
                raise ValueError(name)
            with zipfile.ZipFile(archive) as z:
                exe, = [f for f in z.namelist() if f.lower().endswith(".exe")]
                (stage / dest).write_bytes(z.read(exe))
                for f in z.namelist():
                    if Path(f).name.lower() in ("libcronet.dll", "wintun.dll"):
                        (stage / dest).with_name(Path(f).name).write_bytes(z.read(f))
            print(name, "verified", flush=True)
        stage.rename(target)


if __name__ == "__main__":
    prepare(Path(sys.argv[1]), Path(sys.argv[2]))
