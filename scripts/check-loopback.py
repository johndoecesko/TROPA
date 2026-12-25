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
    else:
        config = dict(inbounds=[dict(listen="127.0.0.1", listen_port=port, type="socks")],
                      outbounds=[dict(type="direct")])
    exe = next(folder.rglob(core + ".exe")).resolve()
    with tempfile.TemporaryDirectory() as work:
        Path(work, "test.json").write_text(json.dumps(config))
        for attempt in range(2):
            process = subprocess.Popen([exe, "run", "-c", "test.json"], cwd=work, stdout=subprocess.DEVNULL)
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
            if socket.socket().connect_ex(("127.0.0.1", port)) == 0:
                raise RuntimeError("port remained open")
    print(core, "204 / stopped / restarted / 204")


if __name__ == "__main__":
    with ThreadingHTTPServer(("127.0.0.1", 0), Endpoint) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        for name in ("xray", "sing-box"):
            check(name, Path(sys.argv[1]), server.server_port)
        server.shutdown()
