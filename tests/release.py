"""Serves a pretend release 99.0.0 on this computer, made from one real package.   release.py PORT PACKAGE
good.json is correct. bad.json lists the wrong checksum."""
import hashlib, http.server, json, os, re, shutil, sys, tempfile

port, package = int(sys.argv[1]), sys.argv[2]
top = tempfile.mkdtemp()
name = re.sub(r"\d+\.\d+\.\d+", "99.0.0", os.path.basename(package), count=1)
shutil.copy(package, os.path.join(top, name))
real = hashlib.sha256(open(package, "rb").read()).hexdigest()
for kind, digest in ("good", real), ("bad", "0" * 64):
    os.mkdir(os.path.join(top, kind))
    with open(os.path.join(top, kind, "SHA256SUMS.txt"), "w", newline="\n") as f:
        f.write("%s  %s\n" % (digest, name))
    with open(os.path.join(top, kind + ".json"), "w") as f:
        json.dump({"tag_name": "v99.0.0", "assets": [
            {"name": name, "browser_download_url": "http://127.0.0.1:%d/%s" % (port, name)},
            {"name": "SHA256SUMS.txt", "browser_download_url": "http://127.0.0.1:%d/%s/SHA256SUMS.txt" % (port, kind)}]}, f)


class Handler(http.server.SimpleHTTPRequestHandler):
    def __init__(self, *a):
        super().__init__(*a, directory=top)

    def log_message(self, *a):
        pass


try:
    http.server.ThreadingHTTPServer(("127.0.0.1", port), Handler).serve_forever()
finally:
    shutil.rmtree(top, ignore_errors=True)
