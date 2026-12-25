"""Offline smoke test: disposable cores, loopback-only listeners, no OS proxy changes."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import threading
import time
import uuid


def launch(*args, **kwargs):
    # Windows may briefly retain an executable handle after a restart.
    for attempt in range(10):
        try:
            return subprocess.Popen(*args, **kwargs)
        except PermissionError as exc:
            if getattr(exc, "winerror", None) != 32 or attempt == 9:
                raise
            time.sleep(.5)


class Endpoint(BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_response(204)
        self.end_headers()


def check(core, folder, http_port):
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    if core == "xray":
        config = dict(inbounds=[dict(listen="127.0.0.1", port=port, protocol="socks",
                                     settings=dict(auth="noauth"))], outbounds=[dict(protocol="freedom")])
    elif core == "mihomo":
        config = {"socks-port": port, "allow-lan": False, "mode": "direct", "bind-address": "127.0.0.1"}
    else:
        config = dict(inbounds=[dict(listen="127.0.0.1", listen_port=port, type="socks")],
                      outbounds=[dict(type="direct")])
    exe = next(folder.rglob(core + ".exe")).resolve()
    with tempfile.TemporaryDirectory() as work:
        Path(work, "test.json").write_text(json.dumps(config))
        for attempt in range(2):
            args = ["-d", work, "-f", "test.json"] if core == "mihomo" else ["run", "-c", "test.json"]
            process = launch([exe, *args], cwd=work, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            try:
                for _ in range(60):
                    if process.poll() is not None:
                        raise RuntimeError(core + " startup failed")
                    req = subprocess.run(["curl.exe", "--noproxy", "invalid.test", "--max-time", "2",
                                          "--socks5", f"127.0.0.1:{port}", "-s", "-o", "NUL",
                                          "-w", "%{http_code}", f"http://127.0.0.1:{http_port}/generate_204"],
                                         capture_output=True)
                    if req.returncode == 0 and req.stdout == b"204":
                        break
                    time.sleep(.1)
                else:
                    raise RuntimeError(core + " probe failed")
            finally:
                process.terminate()
                process.wait(timeout=5)
            with socket.socket() as closed:
                closed.settimeout(.3)
                if closed.connect_ex(("127.0.0.1", port)) == 0:
                    raise RuntimeError("port remained open")
    print(core, "204 / stopped / restarted / 204")


def check_tunnel(folder, http_port):
    """Two independent loopback processes. Refuse success if bypassing a stopped relay."""
    def reserve():
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            return sock.getsockname()[1]

    def probe(port):
        result = subprocess.run(["curl.exe", "--noproxy", "invalid.test", "--max-time", "2",
                                 "--socks5", f"127.0.0.1:{port}", "-s", "-o", "NUL",
                                 "-w", "%{http_code}", f"http://127.0.0.1:{http_port}/generate_204"],
                                capture_output=True)
        return result.returncode == 0 and result.stdout == b"204"

    def start(name, config, work):
        exe = next(folder.rglob(name + ".exe")).resolve()
        Path(work, name + ".json").write_text(json.dumps(config))
        return launch([exe, "run", "-c", name + ".json"], cwd=work,
                                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def verify(client, relay, port):
        for _ in range(5):
            if relay.poll() is not None or client.poll() is not None:
                raise RuntimeError("local relay failed to start")
            if probe(port):
                return
            time.sleep(.15)
        raise RuntimeError("VLESS relay was not reachable")

    local, remote = reserve(), reserve()
    credential = str(uuid.uuid4())
    server_config = dict(inbounds=[dict(listen="127.0.0.1", listen_port=remote, type="vless",
                           users=[dict(uuid=credential)])], outbounds=[dict(type="direct")])
    endpoint = dict(address="127.0.0.1", port=remote, id=credential, encryption="none")
    client_config = dict(inbounds=[dict(protocol="socks", listen="127.0.0.1", port=local,
                                       settings=dict(auth="noauth"))],
                         outbounds=[dict(protocol="vless", settings=endpoint)])
    with tempfile.TemporaryDirectory() as work:
        relay = start("sing-box", server_config, work)
        client = None
        try:
            client = start("xray", client_config, work)
            verify(client, relay, local)
            relay.terminate()
            relay.wait(timeout=5)
            if probe(local):
                raise RuntimeError("unexpected direct fallback")
            relay = start("sing-box", server_config, work)
            verify(client, relay, local)
        finally:
            for proc in (client, relay):
                if proc is not None and proc.poll() is None:
                    proc.terminate()
                    proc.wait(timeout=5)
    print("VLESS Xray -> sing-box: 204 / relay down / request failed / relay up / 204")


if __name__ == "__main__":
    with ThreadingHTTPServer(("127.0.0.1", 0), Endpoint) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        for name in ("xray", "sing-box", "mihomo"):
            check(name, Path(sys.argv[1]), server.server_port)
        check_tunnel(Path(sys.argv[1]), server.server_port)
        server.shutdown()
