"""Stands in for GNOME's display service, with the same method signatures, so the Wayland code can be tested without GNOME."""
import dbus, dbus.service
from dbus.mainloop.glib import DBusGMainLoop
from gi.repository import GLib

NAME = "org.gnome.Mutter.DisplayConfig"
SIZE = 1024


class Display(dbus.service.Object):
    def __init__(self, bus):
        super().__init__(dbus.service.BusName(NAME, bus), "/org/gnome/Mutter/DisplayConfig")
        line = [i * 65535 // (SIZE - 1) for i in range(SIZE)]
        self.serial, self.gamma = 7, {41: [line, line, line]}

    @dbus.service.method(NAME, out_signature="ua(uxiiiiiuaua{sv})a(uxiausauaua{sv})a(uxuudu)ii")
    def GetResources(self):
        crtc = lambda i, mode: (i, i, 0, 0, 1920, 1080, mode, 0, dbus.Array([0], "u"), dbus.Dictionary({}, "sv"))
        return self.serial, [crtc(41, 0), crtc(42, -1)], dbus.Array([], "(uxiausauaua{sv})"), dbus.Array([], "(uxuudu)"), 8192, 8192

    @dbus.service.method(NAME, in_signature="uu", out_signature="aqaqaq")
    def GetCrtcGamma(self, serial, crtc):
        assert serial == self.serial
        return tuple(self.gamma[int(crtc)])

    @dbus.service.method(NAME, in_signature="uuaqaqaq")
    def SetCrtcGamma(self, serial, crtc, r, g, b):
        assert serial == self.serial and len(r) == len(g) == len(b) == SIZE
        self.gamma[int(crtc)] = [list(r), list(g), list(b)]


DBusGMainLoop(set_as_default=True)
Display(dbus.SessionBus())
GLib.MainLoop().run()
