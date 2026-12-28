"""Reads the main screen's real color curve without going through OLED Look.

curve.py            prints red and blue at about 10% input
curve.py R B        waits up to 8 s for those values (within 0.01), exits 1 if they never show up
"""
import ctypes as C, sys, time

if sys.platform == "darwin":
    cg = C.CDLL("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")

    def read():
        d = cg.CGMainDisplayID()
        n = cg.CGDisplayGammaTableCapacity(d)
        r, g, b, got = (C.c_float * n)(), (C.c_float * n)(), (C.c_float * n)(), C.c_uint32()
        assert cg.CGGetDisplayTransferByTable(d, n, r, g, b, C.byref(got)) == 0
        i = round((got.value - 1) * 0.102)
        return r[i], b[i]
else:
    x, rr = C.CDLL("libX11.so.6"), C.CDLL("libXrandr.so.2")

    class Gamma(C.Structure):
        _fields_ = [("size", C.c_int), ("r", C.POINTER(C.c_ushort)), ("g", C.POINTER(C.c_ushort)), ("b", C.POINTER(C.c_ushort))]

    class Resources(C.Structure):
        _fields_ = [("t", C.c_ulong), ("ct", C.c_ulong), ("ncrtc", C.c_int), ("crtcs", C.POINTER(C.c_ulong))]

    x.XOpenDisplay.restype = C.c_void_p
    x.XDefaultRootWindow.argtypes, x.XDefaultRootWindow.restype = [C.c_void_p], C.c_ulong
    rr.XRRGetScreenResourcesCurrent.argtypes, rr.XRRGetScreenResourcesCurrent.restype = [C.c_void_p, C.c_ulong], C.POINTER(Resources)
    rr.XRRGetCrtcGamma.argtypes, rr.XRRGetCrtcGamma.restype = [C.c_void_p, C.c_ulong], C.POINTER(Gamma)
    display = x.XOpenDisplay(None)

    def read():
        res = rr.XRRGetScreenResourcesCurrent(display, x.XDefaultRootWindow(display)).contents
        g = rr.XRRGetCrtcGamma(display, res.crtcs[0]).contents
        i = round((g.size - 1) * 0.102)
        return g.r[i] / 65535, g.b[i] / 65535

want = [float(a) for a in sys.argv[1:]]
end = time.time() + (8 if want else 0)
while True:
    now = read()
    ok = not want or all(abs(a - b) < 0.01 for a, b in zip(now, want))
    if ok or time.time() > end:
        break
    time.sleep(0.2)
print("%s  red %.3f blue %.3f%s" % ("PASS" if ok else "FAIL", *now, "  expected %.3f %.3f" % tuple(want) if want else ""))
sys.exit(0 if ok else 1)
