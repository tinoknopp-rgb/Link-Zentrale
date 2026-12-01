"""Setzt eine Vorlage mit Test-Werten ein (für den Prüf-Build der Link-Zentrale): python vorlagen/einsetzen.py android /tmp/x"""
import os, sys
typ, ziel = sys.argv[1], sys.argv[2]
v = {"APP": "TestApp", "PAKET": "io.github.test.testapp", "PAKETPFAD": "io/github/test/testapp", "KONTO": "test", "BESCHREIBUNG": "Eine \\\"Test\\\" App"}
def rep(t):
    for k, w in v.items(): t = t.replace("{{" + k + "}}", w)
    return t
quelle = os.path.join(os.path.dirname(__file__), typ)
for root, _, fs in os.walk(quelle):
    for f in fs:
        src = os.path.join(root, f); dst = os.path.join(ziel, rep(os.path.relpath(src, quelle)))
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        with open(src, encoding="utf-8") as i, open(dst, "w", encoding="utf-8") as o: o.write(rep(i.read()))
