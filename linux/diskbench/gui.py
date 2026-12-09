# GTK 4 / libadwaita interface. Same structure as the Windows app: disks on the left, four tabs on the right.
import math
import os
import threading
import time

import gi

gi.require_version("Gtk", "4.0")
gi.require_version("Adw", "1")
gi.require_version("Graphene", "1.0")
from gi.repository import Adw, Gdk, Gio, GLib, Graphene, Gtk, Pango  # noqa: E402

from . import __version__  # noqa: E402
from . import bench as B  # noqa: E402
from . import demo as Demo  # noqa: E402
from . import disks as Disks  # noqa: E402
from . import loc as L  # noqa: E402
from . import repair as R  # noqa: E402
from . import report as Rep  # noqa: E402
from .model import health_label, self_assessment  # noqa: E402
from .priv import Priv  # noqa: E402
from .specs import expect, judge, search_url  # noqa: E402

APP_ID = "io.github.bigrunz_sys.DiskBench"

CSS = """
.db-sidebar { background-color: alpha(@view_fg_color, 0.035); }
.db-card { background-color: @card_bg_color; border-radius: 14px; padding: 22px 24px; margin-bottom: 18px;
           box-shadow: 0 1px 3px alpha(black, 0.08), 0 0 0 1px alpha(black, 0.03); }
.db-tile { background-color: alpha(@view_fg_color, 0.05); border-radius: 12px; padding: 10px 14px; }
.db-soft-accent { background-color: alpha(@accent_bg_color, 0.12); border-radius: 12px; padding: 14px 18px; margin-bottom: 18px; }
.db-soft-warn { background-color: alpha(@warning_bg_color, 0.16); border-radius: 12px; padding: 14px 18px; margin-bottom: 18px; }
.db-soft-ok { background-color: alpha(@success_bg_color, 0.14); border-radius: 14px; padding: 16px 22px; margin-bottom: 18px; }
.db-title { font-size: 24px; font-weight: 700; }
.db-h2 { font-size: 17px; font-weight: 600; }
.db-big { font-size: 28px; font-weight: 600; }
.db-tile-value { font-size: 19px; font-weight: 600; }
.db-ring-label { font-size: 26px; font-weight: 600; }
.db-dot { min-width: 9px; min-height: 9px; border-radius: 99px; }
.db-dot.green { background-color: @success_color; }
.db-dot.orange { background-color: @warning_color; }
.db-dot.red { background-color: @error_color; }
.db-dot.blue { background-color: @accent_color; }
.db-dot.indigo { background-color: #7a5af8; }
.db-dot.gray { background-color: alpha(@view_fg_color, 0.3); }
.db-green { color: @success_color; }
.db-orange { color: @warning_color; }
.db-red { color: @error_color; }
.db-accent { color: @accent_color; }
progressbar.db-read > trough > progress { background-color: @accent_bg_color; }
progressbar.db-write > trough > progress { background-color: #7a5af8; }
progressbar.db-warn > trough > progress { background-color: @warning_color; }
progressbar > trough, progressbar > trough > progress { min-height: 6px; border-radius: 99px; }
.db-tab { padding: 4px 14px; }
.db-row-sep { border-bottom: 1px solid alpha(@view_fg_color, 0.08); }
.db-zebra { background-color: alpha(@view_fg_color, 0.035); border-radius: 6px; }
"""

LEVEL_DOT = {R.OK: "green", R.INFO: "blue", R.WARN: "orange", R.PROBLEM: "red"}
HEALTH_DOT = {0: "green", 1: "orange", 2: "red"}
HEALTH_TEXT = {0: "db-green", 1: "db-orange", 2: "db-red"}


def ui(fn, *a):
    GLib.idle_add(lambda: (fn(*a), False)[1])


def label(text, css=None, wrap=False, xalign=0.0, selectable=False):
    lb = Gtk.Label(label=text or "", xalign=xalign)
    if wrap:
        lb.set_wrap(True)
        lb.set_wrap_mode(Pango.WrapMode.WORD_CHAR)
        lb.set_natural_wrap_mode(Gtk.NaturalWrapMode.WORD) if hasattr(lb, "set_natural_wrap_mode") else None
    if selectable:
        lb.set_selectable(True)
    for c in (css or "").split():
        lb.add_css_class(c)
    return lb


def vbox(*children, spacing=0, css=None):
    b = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=spacing)
    for c in children:
        if c is not None:
            b.append(c)
    for c in (css or "").split():
        b.add_css_class(c)
    return b


def hbox(*children, spacing=0, css=None):
    b = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=spacing)
    for c in children:
        if c is not None:
            b.append(c)
    for c in (css or "").split():
        b.add_css_class(c)
    return b


def dot(color, size=9):
    d = Gtk.Box()
    d.add_css_class("db-dot")
    d.add_css_class(color)
    d.set_size_request(size, size)
    d.set_valign(Gtk.Align.CENTER)
    d.set_halign(Gtk.Align.CENTER)
    return d


def card(*children, spacing=10):
    return vbox(*children, spacing=spacing, css="db-card")


def set_class(w, cls, choices=("db-green", "db-orange", "db-red", "db-accent", "dim-label")):
    for c in choices:
        w.remove_css_class(c)
    if cls:
        w.add_css_class(cls)


def kv_grid(rows, key_width=150):
    g = Gtk.Grid(column_spacing=16, row_spacing=10)
    for i, row in enumerate(rows):
        k, v = row[0], row[1]
        cls = row[2] if len(row) > 2 else None
        kl = label(k, "dim-label")
        kl.set_size_request(key_width, -1)
        kl.set_valign(Gtk.Align.START)
        vl = label(v if v not in (None, "") else "—", cls, wrap=True, selectable=True)
        vl.set_hexpand(True)
        g.attach(kl, 0, i, 1, 1)
        g.attach(vl, 1, i, 1, 1)
    return g


def two_columns(a, b):
    g = Gtk.Grid(column_spacing=36, column_homogeneous=True)
    g.attach(a, 0, 0, 1, 1)
    g.attach(b, 1, 0, 1, 1)
    return g


def open_uri(uri):
    try:
        Gio.AppInfo.launch_default_for_uri(uri, None)
    except Exception:
        pass


class Ring(Gtk.DrawingArea):
    def __init__(self, frac, color, size=176, width=14):
        super().__init__()
        self.frac, self.color, self.width = frac, color, width
        self.set_size_request(size, size)
        self.set_draw_func(self.draw)

    def draw(self, area, cr, w, h):
        rgba = self.get_color() if hasattr(self, "get_color") else Gdk.RGBA(0.5, 0.5, 0.5, 1)
        r = min(w, h) / 2 - self.width / 2 - 1
        cx, cy = w / 2, h / 2
        cr.set_line_width(self.width)
        cr.set_source_rgba(rgba.red, rgba.green, rgba.blue, 0.10)
        cr.arc(cx, cy, r, 0, 2 * math.pi)
        cr.stroke()
        if self.frac > 0:
            col = {"green": (0.18, 0.76, 0.49), "orange": (0.90, 0.65, 0.04), "red": (0.88, 0.11, 0.14)}.get(self.color, (0.6, 0.6, 0.6))
            cr.set_source_rgb(*col)
            cr.set_line_cap(1)
            cr.arc(cx, cy, r, -math.pi / 2, -math.pi / 2 + 2 * math.pi * min(1.0, self.frac))
            cr.stroke()


class Cell:
    def __init__(self, write, read_only):
        self.value = label("—", "db-big")
        unit = label("MB/s", "dim-label")
        unit.set_valign(Gtk.Align.END)
        unit.set_margin_bottom(5)
        self.bar = Gtk.ProgressBar()
        self.bar.add_css_class("db-write" if write else "db-read")
        self.sub = label(L.T("not run (read only)") if write and read_only else " ", "dim-label caption")
        self.note = label("", "caption", wrap=True)
        self.note.set_visible(False)
        self.box = vbox(hbox(self.value, unit, spacing=6), self.bar, self.sub, self.note, spacing=5)
        self.box.set_valign(Gtk.Align.CENTER)
        self.box.set_margin_top(12)
        self.box.set_margin_bottom(12)
        self.box.set_hexpand(True)


def log_frac(mbps):
    return min(1.0, math.log10(1 + mbps) / math.log10(1 + 8000))


class BenchState:
    """results and status kept per disk, so switching disks does not lose them"""
    def __init__(self):
        self.results = {}           # (t, write) -> TestResult
        self.notes = {}             # (t, write) -> (text, cls)
        self.status = L.T("Ready")
        self.status_cls = "dim-label"
        self.live = ""
        self.live_cls = None
        self.verdict = None
        self.verdict_warn = False
        self.profile = None
        self.read_only = None


class MainWindow:
    def __init__(self, app, opts):
        self.app, self.opts = app, opts
        self.demo = bool(opts.demo)
        self.priv = Priv()
        if self.demo:
            self.priv.root = True        # display only: nothing real is touched in demo mode
        self.disks = []
        self.sel = None
        self.tab = opts.tab if opts.tab in ("overview", "smart", "bench", "repair") else "overview"
        self.busy = False
        self.bench_running = False
        self.bench_cancel = False
        self.bench_states = {}
        self.repair_states = {}
        self.sessions = []
        self.maint = []
        self.report_path = Rep.new_report_path()
        self.report_lock = threading.Lock()
        self.cells = {}
        if getattr(opts, "quick", False):       # tests: small file, one short run
            self.bench_opts = {"file_size": 256 << 20, "runs": 1, "seconds": 3}
        self.win = Adw.ApplicationWindow(application=app, title="DiskBench")
        size = (1240, 820)
        if getattr(opts, "size", None):
            size = tuple(int(x) for x in opts.size.lower().split("x"))
        self.win.set_default_size(*size)
        self.win.set_icon_name("diskbench")
        self.win.connect("close-request", self.on_close)
        self.toasts = Adw.ToastOverlay()
        self.win.set_content(self.toasts)
        self.build()
        if not self.demo:
            try:
                vm = Gio.VolumeMonitor.get()
                for sig in ("drive-connected", "drive-disconnected", "mount-added", "mount-removed"):
                    vm.connect(sig, lambda *a: self.schedule_refresh())
                self._vm = vm
            except Exception:
                pass
        self._refresh_source = None
        self.win.present()
        GLib.idle_add(lambda: (self.load_disks(), False)[1])

    # ------------------------------------------------------------------ layout
    def build(self):
        root = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL)
        self.toasts.set_child(root)

        # sidebar
        side = vbox(css="db-sidebar")
        side.set_size_request(280, -1)
        sh = Adw.HeaderBar()
        sh.set_show_end_title_buttons(False)
        sh.add_css_class("flat")
        icon = Gtk.Image.new_from_icon_name("diskbench")
        icon.set_pixel_size(22)
        sh.set_title_widget(hbox(icon, label("DiskBench", "heading"), spacing=8))
        side.append(sh)
        lb = label(L.T("Disks"), "dim-label caption-heading")
        lb.set_margin_start(18)
        lb.set_margin_top(6)
        lb.set_margin_bottom(4)
        side.append(lb)
        self.disk_list = Gtk.ListBox()
        self.disk_list.add_css_class("navigation-sidebar")
        self.disk_list.connect("row-selected", self.on_row)
        sc = Gtk.ScrolledWindow(vexpand=True)
        sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        sc.set_child(self.disk_list)
        side.append(sc)

        self.banner = vbox(label(L.T("Limited mode"), "heading db-orange"),
                           label(L.T("Without root access the SMART data cannot be read."), "caption", wrap=True), spacing=4, css="db-soft-warn")
        self.unlock_btn = Gtk.Button(label=L.T("Unlock"))
        self.unlock_btn.add_css_class("pill")
        self.unlock_btn.set_margin_top(6)
        self.unlock_btn.connect("clicked", lambda b: self.unlock())
        self.banner.append(self.unlock_btn)
        self.banner.set_margin_start(12)
        self.banner.set_margin_end(12)
        self.banner.set_visible(not self.priv.available)
        side.append(self.banner)

        def side_btn(text, icon_name, cb):
            b = Gtk.Button()
            b.add_css_class("flat")
            b.set_child(hbox(Gtk.Image.new_from_icon_name(icon_name), label(text), spacing=10))
            b.connect("clicked", lambda *_: cb())
            return b
        self.refresh_btn = side_btn(L.T("Refresh disks"), "view-refresh-symbolic", self.load_disks)
        actions = vbox(self.refresh_btn, side_btn(L.T("Open report"), "text-x-generic-symbolic", self.open_report),
                       side_btn(L.T("Reports folder"), "folder-symbolic", self.open_folder), spacing=2)
        actions.set_margin_start(8)
        actions.set_margin_end(8)
        side.append(actions)

        self.prefs = vbox(spacing=8)
        self.prefs.set_margin_start(16)
        self.prefs.set_margin_end(16)
        self.prefs.set_margin_top(12)
        self.prefs.append(label(L.T("Language"), "dim-label caption-heading"))
        langs = hbox(css="linked")
        first = None
        for code, name in zip(L.LANGUAGES, L.LANGUAGE_NAMES):
            t = Gtk.ToggleButton(label=code.upper())
            t.set_tooltip_text(name)
            if first is None:
                first = t
            else:
                t.set_group(first)
            t.set_active(code == L.Lang)
            t.connect("toggled", lambda b, c=code: b.get_active() and self.apply_prefs(c, None))
            langs.append(t)
        self.prefs.append(langs)
        self.dark_switch = Gtk.Switch(active=Adw.StyleManager.get_default().get_dark())
        self.dark_switch.set_valign(Gtk.Align.CENTER)
        self.dark_switch.connect("notify::active", lambda s, p: self.apply_prefs(None, s.get_active()))
        self.prefs.append(hbox(self.dark_switch, label(L.T("Dark mode")), spacing=10))
        side.append(self.prefs)
        ver = label("DiskBench %s%s" % (__version__, "  ·  demo" if self.demo else "  ·  root" if self.priv.available else ""), "dim-label caption")
        ver.set_margin_start(16)
        ver.set_margin_top(10)
        ver.set_margin_bottom(14)
        self.version_label = ver
        side.append(ver)
        root.append(side)
        root.append(Gtk.Separator(orientation=Gtk.Orientation.VERTICAL))

        # main area
        main = vbox()
        main.set_hexpand(True)
        hb = Adw.HeaderBar()
        hb.add_css_class("flat")
        hb.set_show_start_title_buttons(False)
        tabs = hbox(css="linked")
        self.tab_buttons = {}
        first = None
        for key, text in (("overview", L.T("Overview")), ("smart", "SMART"), ("bench", L.T("Benchmark")), ("repair", L.T("Repair"))):
            t = Gtk.ToggleButton(label=text)
            t.add_css_class("db-tab")
            if first is None:
                first = t
            else:
                t.set_group(first)
            t.set_active(key == self.tab)
            t.connect("toggled", lambda b, k=key: b.get_active() and self.set_tab(k))
            self.tab_buttons[key] = t
            tabs.append(t)
        hb.set_title_widget(tabs)
        main.append(hb)

        self.stack = Gtk.Stack()
        self.stack.set_vexpand(True)
        spinner = Gtk.Spinner(spinning=True)
        spinner.set_size_request(32, 32)
        self.loading_text = label(L.T("Reading information..."), "dim-label", xalign=0.5)
        loading = vbox(spinner, label(L.T("Scanning disks"), "title-3", xalign=0.5), self.loading_text, spacing=12)
        loading.set_valign(Gtk.Align.CENTER)
        self.stack.add_named(loading, "loading")
        self.scroll = Gtk.ScrolledWindow()
        self.scroll.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        clamp = Adw.Clamp(maximum_size=1060, tightening_threshold=900)
        self.page = vbox()
        self.page.set_margin_start(28)
        self.page.set_margin_end(28)
        self.page.set_margin_top(8)
        self.page.set_margin_bottom(28)
        clamp.set_child(self.page)
        self.scroll.set_child(clamp)
        self.stack.add_named(self.scroll, "content")
        main.append(self.stack)
        root.append(main)

    def toast(self, text):
        self.toasts.add_toast(Adw.Toast(title=text, timeout=6))

    def message(self, heading, body, buttons=None, cb=None):
        """buttons: list of (id, label, appearance) ; cb(id)"""
        buttons = buttons or [("ok", "OK", None)]
        if hasattr(Adw, "AlertDialog"):
            dlg = Adw.AlertDialog(heading=heading, body=body)
            for bid, text, app in buttons:
                dlg.add_response(bid, text)
                if app == "suggested":
                    dlg.set_response_appearance(bid, Adw.ResponseAppearance.SUGGESTED)
                elif app == "destructive":
                    dlg.set_response_appearance(bid, Adw.ResponseAppearance.DESTRUCTIVE)
            dlg.connect("response", lambda d, r: cb and cb(r))
            dlg.present(self.win)
        elif not hasattr(Adw, "MessageDialog"):        # libadwaita 1.1 (Ubuntu 22.04)
            dlg = Gtk.MessageDialog(transient_for=self.win, modal=True, text=heading, secondary_text=body)
            ids = [b[0] for b in buttons]
            for i, (bid, text, app) in enumerate(buttons):
                dlg.add_button(text, i)
            dlg.connect("response", lambda d, r: (d.destroy(), cb(ids[r]) if cb and 0 <= r < len(ids) else None))
            dlg.present()
        else:
            dlg = Adw.MessageDialog(transient_for=self.win, heading=heading, body=body)
            for bid, text, app in buttons:
                dlg.add_response(bid, text)
                if app == "suggested":
                    dlg.set_response_appearance(bid, Adw.ResponseAppearance.SUGGESTED)
                elif app == "destructive":
                    dlg.set_response_appearance(bid, Adw.ResponseAppearance.DESTRUCTIVE)
            dlg.connect("response", lambda d, r: cb and cb(r))
            dlg.present()

    def confirm(self, heading, body, ok_label, cb, destructive=False):
        self.message(heading, body, [("cancel", L.T("Cancel"), None), ("ok", ok_label, "destructive" if destructive else "suggested")],
                     lambda r: r == "ok" and cb())

    def wait_msg(self):
        self.message("DiskBench", L.T("Wait until the current operation is finished."))

    # ------------------------------------------------------------------ prefs, root
    def apply_prefs(self, lang, dark):
        if self.bench_running or self.busy:
            self.wait_msg()
            return
        if dark is not None:
            Adw.StyleManager.get_default().set_color_scheme(Adw.ColorScheme.FORCE_DARK if dark else Adw.ColorScheme.FORCE_LIGHT)
            L.Settings.theme = "dark" if dark else "light"
        if lang is not None and lang != L.Lang:
            L.set_language(lang)
            L.Settings.language = lang
            self.bench_states.clear()
            self.repair_states.clear()
            GLib.idle_add(self.rebuild)
        if not self.demo:
            L.Settings.save()

    def rebuild(self):
        self.build()
        self.load_disks()
        return False

    def unlock(self):
        if self.bench_running or self.busy:
            self.wait_msg()
            return
        self.unlock_btn.set_sensitive(False)

        def work():
            err = self.priv.unlock()
            ui(done, err)

        def done(err):
            self.unlock_btn.set_sensitive(True)
            if err:
                self.message("DiskBench", err)
                return
            self.banner.set_visible(False)
            self.version_label.set_text("DiskBench %s  ·  root" % __version__)
            self.repair_states.clear()
            self.load_disks()
        threading.Thread(target=work, daemon=True).start()

    def on_close(self, *a):
        if self.bench_running:
            self.confirm("DiskBench", L.T("A speed test is running. Stop it and close DiskBench?"), L.T("Stop"),
                         lambda: self._stop_and_close(), destructive=True)
            return True
        self.priv.close()
        return False

    def _stop_and_close(self):
        self.bench_cancel = True
        self.priv.cancel()
        self.close_after_bench = True

    # ------------------------------------------------------------------ disks
    def schedule_refresh(self):
        if self._refresh_source:
            GLib.source_remove(self._refresh_source)
        self._refresh_source = GLib.timeout_add_seconds(3, self._auto_refresh)

    def _auto_refresh(self):
        self._refresh_source = None
        if self.bench_running or self.busy:
            self.refresh_later = True
        else:
            self.load_disks()
        return False

    def load_disks(self):
        if self.bench_running or self.busy:
            return
        if self.demo:
            self.disks = Demo.disks()
            self.stack.set_visible_child_name("content")
            self.populate()
            return
        self.stack.set_visible_child_name("loading")
        self.refresh_btn.set_sensitive(False)

        def work():
            err, lst = None, None
            try:
                reader = self.priv.read_smart if self.priv.available else (lambda p, u: (None, None))
                lst = Disks.collect(lambda m: ui(self.loading_text.set_text, m), reader)
            except Exception as e:
                err = str(e)
            ui(done, lst, err)

        def done(lst, err):
            self.refresh_btn.set_sensitive(True)
            self.stack.set_visible_child_name("content")
            if err:
                self.message("DiskBench", L.T("The scan failed:") + " " + err)
                return
            self.disks = lst
            self.populate()
            self.write_report()
        threading.Thread(target=work, daemon=True).start()

    def populate(self):
        keep = self.sel.name if self.sel else None
        while (row := self.disk_list.get_row_at_index(0)) is not None:
            self.disk_list.remove(row)
        select = None
        for d in self.disks:
            icon = Gtk.Image.new_from_icon_name("drive-removable-media-symbolic" if d.is_usb else "drive-harddisk-symbolic")
            icon.set_pixel_size(28)
            mounts = " ".join(v.mountpoint for v in d.volumes if not v.mountpoint.startswith("/boot"))
            sub = L.bytes_dec(d.size) + "  ·  " + d.bus_name + ("  ·  " + mounts if mounts else "")
            name = label(d.model, "heading")
            name.set_ellipsize(Pango.EllipsizeMode.END)
            subl = label(sub, "dim-label caption")
            subl.set_ellipsize(Pango.EllipsizeMode.END)
            txt = vbox(name, subl, spacing=2)
            txt.set_hexpand(True)
            dt = dot(HEALTH_DOT.get(d.health, "gray"))
            dt.set_tooltip_text(L.T("Health:") + " " + health_label(d))
            box = hbox(icon, txt, dt, spacing=12)
            box.set_margin_top(8)
            box.set_margin_bottom(8)
            box.set_margin_start(6)
            box.set_margin_end(6)
            row = Gtk.ListBoxRow()
            row.set_child(box)
            row.disk = d
            self.disk_list.append(row)
            if select is None or d.name == keep:
                select = row
        if select is not None:
            self.disk_list.select_row(select)
        else:
            self.sel = None
            self.show_page()

    def on_row(self, lb, row):
        if row is None:
            return
        self.sel = row.disk
        self.show_page()

    def set_tab(self, key):
        self.tab = key
        self.show_page()

    # ------------------------------------------------------------------ pages
    def clear_page(self):
        while (c := self.page.get_first_child()) is not None:
            self.page.remove(c)

    def header(self, title, subtitle):
        t = label(title, "db-title", wrap=True)
        s = label(subtitle, "dim-label", wrap=True)
        h = vbox(t, s, spacing=4)
        h.set_margin_bottom(20)
        h.set_margin_top(8)
        self.page.append(h)

    def show_page(self):
        self.clear_page()
        d = self.sel
        if d is None:
            self.header("DiskBench", L.T("No disks found"))
            self.page.append(card(label(L.T("No disks were found. Press \"Refresh disks\" to try again."), "dim-label", wrap=True)))
            return
        if self.tab == "bench":
            self.build_bench(d)
        elif self.tab == "repair":
            self.header(d.model, L.F("Safe checks and repairs  ·  disk {0}  ·  your files are not touched", d.name))
            self.build_repair(d)
        elif self.tab == "smart":
            self.header(d.model, L.F("Disk {0}  ·  {1}  ·  {2}  ·  {3}", d.name, L.bytes_dec(d.size), d.bus_name, d.media_name))
            self.build_smart(d)
        else:
            self.header(d.model, L.F("Disk {0}  ·  {1}  ·  {2}  ·  {3}", d.name, L.bytes_dec(d.size), d.bus_name, d.media_name))
            self.build_overview(d)
        self.scroll.get_vadjustment().set_value(0)

    def tile(self, title, value, sub=None, cls=None):
        t = vbox(label(title, "dim-label caption"), label(value, "db-tile-value " + (cls or "")), spacing=2, css="db-tile")
        if sub:
            t.append(label(sub, "dim-label caption"))
        t.set_size_request(150, -1)
        return t

    def build_overview(self, d):
        color = HEALTH_DOT.get(d.health, "gray")
        frac = d.life / 100.0 if d.life is not None else (1.0 if d.health >= 0 else 0)
        ring = Ring(frac, color)
        center = vbox(label(health_label(d), "db-ring-label " + HEALTH_TEXT.get(d.health, "dim-label"), xalign=0.5),
                      label(L.F("Remaining life {0}%", d.life) if d.life is not None else L.T("Health status"), "dim-label caption", xalign=0.5))
        center.set_valign(Gtk.Align.CENTER)
        center.set_halign(Gtk.Align.CENTER)
        ov = Gtk.Overlay()
        ov.set_child(ring)
        ov.add_overlay(center)
        ov.set_valign(Gtk.Align.START)

        right = vbox(label(L.T("Health status"), "db-h2"), spacing=6)
        right.set_hexpand(True)
        if d.health == 0 and not d.reasons:
            right.append(label(L.T("No problems found: all SMART values are within the normal range."), "dim-label", wrap=True))
        elif d.health < 0:
            right.append(label(L.T("The health status cannot be determined: SMART data not available."), "dim-label", wrap=True))
        for r in d.reasons:
            right.append(hbox(dot(color, 7), label(r, wrap=True), spacing=9))
        tiles = Gtk.FlowBox(selection_mode=Gtk.SelectionMode.NONE, max_children_per_line=3, min_children_per_line=2,
                            column_spacing=10, row_spacing=10, homogeneous=True)
        tiles.set_margin_top(14)
        tcls = None
        if d.temperature is not None:
            lim = 70 if d.is_ssd else 55
            tcls = "db-red" if d.temperature >= lim else "db-orange" if d.temperature >= lim - 10 else None
        items = [self.tile(L.T("Temperature"), "%d °C" % d.temperature if d.temperature is not None else "—", None, tcls),
                 self.tile(L.T("Power-on hours"), (L.number(d.power_on_hours) + " h") if d.power_on_hours is not None else "—",
                           L.F("about {0:0.#} days", d.power_on_hours / 24.0) if d.power_on_hours is not None else None),
                 self.tile(L.T("Power cycles"), L.number(d.power_cycles) if d.power_cycles is not None else "—")]
        if d.is_ssd or d.life is not None:
            items.append(self.tile(L.T("Remaining life"), "%d%%" % d.life if d.life is not None else "—", None,
                                   "db-orange" if d.life is not None and d.life <= 10 else None))
        items.append(self.tile(L.T("Data written"), L.bytes_dec(d.written) if d.written is not None else "—", L.T("estimate") if d.written_note else None))
        items.append(self.tile(L.T("Data read"), L.bytes_dec(d.read) if d.read is not None else "—"))
        for it in items:
            tiles.append(it)
        child = tiles.get_first_child()
        while child is not None:
            child.set_can_focus(False)
            child = child.get_next_sibling()
        right.append(tiles)
        hero = hbox(ov, right, spacing=36)
        self.page.append(card(hero))

        left = [(L.T("Model"), d.model), (L.T("Serial number"), d.serial), (L.T("Firmware"), d.firmware),
                (L.T("Capacity"), L.bytes_dec(d.size) + "  (" + L.bytes_bin(d.size) + ")"), (L.T("Interface"), d.bus_name),
                (L.T("Type"), d.media_name)]
        sa = self_assessment(d)
        right_kv = [(L.T("Device"), d.path),
                    (L.T("Sectors"), L.F("{0} B logical  ·  {1}", d.logical_sector, L.F("{0} B physical", d.physical_sector) if d.physical_sector else "—")),
                    (L.T("Partitions"), {"gpt": "GPT", "dos": "MBR"}.get(d.pttype, "—")),
                    (L.T("System disk"), L.T("Yes") if d.is_system else L.T("No")),
                    (L.T("SMART self-assessment"), sa, "db-red" if d.smart and d.smart.passed is False else "db-green" if d.smart and d.smart.passed else None),
                    (L.T("SMART source"), d.smart.source if d.smart else L.T("Not available"))]
        self.page.append(card(label(L.T("Information"), "db-h2"), two_columns(kv_grid(left, 130), kv_grid(right_kv, 150)), spacing=14))

        vols = card(label(L.T("Volumes"), "db-h2"), spacing=12)
        if not d.partitions and not d.volumes:
            vols.append(label(L.T("No partitions"), "dim-label"))
        for v in d.volumes:
            vols.append(self.volume_row(v))
        unmounted = [p for p in d.partitions if not p.mounted]
        if unmounted:
            txt = "   ·   ".join((p.kind or L.F("Partition {0}", p.number)) + "  " + L.bytes_dec(p.size) for p in unmounted)
            vols.append(label(L.T("Not mounted:") + "  " + txt, "dim-label caption", wrap=True))
        self.page.append(vols)

        if d.notes:
            n = card(label(L.T("Diagnostics"), "db-h2"), spacing=6)
            for s in d.notes:
                n.append(label("•  " + s, "dim-label", wrap=True))
            self.page.append(n)

    def volume_row(self, v):
        badge = Gtk.Image.new_from_icon_name("folder-symbolic")
        badge.set_pixel_size(22)
        badge.set_valign(Gtk.Align.START)
        badge.set_margin_top(2)
        badge.add_css_class("db-accent")
        top = hbox(label(v.label or v.mountpoint, "heading"), spacing=8)
        if v.label:
            top.append(label(v.mountpoint, "dim-label caption"))
        free = label(L.F("{0} free of {1}", L.bytes_dec(v.free), L.bytes_dec(v.total)) if v.total > 0 else "", "dim-label caption", xalign=1)
        free.set_hexpand(True)
        top.append(free)
        used = (v.total - v.free) / v.total if v.total > 0 else 0
        bar = Gtk.ProgressBar(fraction=used)
        bar.add_css_class("db-warn" if used >= 0.9 else "db-read")
        info = vbox(top, bar, label((v.fstype or "—") + "  ·  " + (v.part.kind if v.part and v.part.kind else v.device) + "  ·  " +
                                    L.F("{0:0}% used", used * 100), "dim-label caption"), spacing=6)
        info.set_hexpand(True)
        return hbox(badge, info, spacing=14)

    def build_smart(self, d):
        s = d.smart
        if s is None:
            c = card(label(L.T("SMART data not available"), "db-h2"),
                     label(L.T("Without root access the SMART data cannot be read. Use \"Unlock\" in the sidebar.") if not self.priv.available
                           else L.T("The disk or the controller does not expose SMART data (this happens with some USB enclosures, RAID controllers and virtual disks)."),
                           "dim-label", wrap=True), spacing=8)
            for n in d.notes:
                c.append(label("•  " + n, "dim-label caption", wrap=True))
            self.page.append(c)
        elif s.nvme is not None:
            n = s.nvme
            a = [("Critical Warning", L.T("None") if n.critical_warning == 0 else "0x%02X" % n.critical_warning, "db-green" if n.critical_warning == 0 else "db-red"),
                 (L.T("Temperature"), "%d °C" % n.temperature),
                 (L.T("Available spare"), L.F("{0}%  (threshold {1}%)", n.available_spare, n.spare_threshold), "db-red" if n.available_spare < n.spare_threshold else None),
                 (L.T("Percentage used"), "%d%%" % n.percent_used, "db-orange" if n.percent_used >= 90 else None),
                 (L.T("Data read"), L.bytes_dec(n.data_units_read * 512000.0) + "  (" + L.F("{0:N0} units", n.data_units_read) + ")"),
                 (L.T("Data written"), L.bytes_dec(n.data_units_written * 512000.0) + "  (" + L.F("{0:N0} units", n.data_units_written) + ")"),
                 (L.T("Read commands"), L.number(n.host_reads)), (L.T("Write commands"), L.number(n.host_writes)),
                 (L.T("Controller busy time"), L.number(n.busy_minutes) + " min")]
            b = [(L.T("Power cycles"), L.number(n.power_cycles)), (L.T("Power-on hours"), L.number(n.power_on_hours) + " h"),
                 (L.T("Unsafe shutdowns"), L.number(n.unsafe_shutdowns)),
                 (L.T("Integrity errors"), L.number(n.media_errors), "db-red" if n.media_errors else "db-green"),
                 (L.T("Error log entries"), L.number(n.error_log_entries)),
                 (L.T("Time above warning temp."), L.number(n.warning_temp_minutes) + " min"),
                 (L.T("Time above critical temp."), L.number(n.critical_temp_minutes) + " min", "db-orange" if n.critical_temp_minutes else None)]
            b += [(L.F("Temperature sensor {0}", i + 1), "%d °C" % t) for i, t in enumerate(n.sensors)]
            self.page.append(card(label("NVMe  ·  SMART / Health Information", "db-h2"), two_columns(kv_grid(a, 180), kv_grid(b, 200)), spacing=14))
        else:
            g = Gtk.Grid(column_spacing=14, row_spacing=0)
            heads = ["", "ID", L.T("Attribute"), L.T("Current"), L.T("Worst"), L.T("Threshold"), L.T("Raw value")]
            for c, h in enumerate(heads):
                lb = label(h, "dim-label caption-heading", xalign=1.0 if c >= 3 else 0.0)
                lb.set_margin_bottom(8)
                g.attach(lb, c, 0, 1, 1)
            for i, a in enumerate(s.attributes, start=1):
                warn = a.id in (0x05, 0xC5, 0xC6) and a.raw32 > 0
                bg = Gtk.Box()
                if i % 2 == 1:
                    bg.add_css_class("db-zebra")
                g.attach(bg, 0, i, len(heads), 1)
                dt = dot("red" if a.failing else "orange" if warn else "green", 8)
                dt.set_tooltip_text(L.T("Below threshold") if a.failing else L.T("Caution") if warn else "OK")
                dt.set_margin_start(8)
                g.attach(dt, 0, i, 1, 1)
                vals = ["%02X" % a.id, a.name, str(a.current), str(a.worst), str(a.threshold) if a.has_threshold else "—", L.number(a.raw)]
                for c, v in enumerate(vals):
                    lb = label(v, ("dim-label" if c == 0 else "db-red" if a.failing and 2 <= c <= 4 else None), xalign=1.0 if c >= 2 else 0.0)
                    lb.set_margin_top(8)
                    lb.set_margin_bottom(8)
                    if c == 1:
                        lb.set_hexpand(True)
                        lb.set_tooltip_text(a.name + ("  (pre-fail)" if a.prefail else ""))
                    if c == 5:
                        lb.set_margin_end(8)
                    g.attach(lb, c + 1, i, 1, 1)
            self.page.append(card(label(L.T("SMART attributes"), "db-h2"), g, spacing=14))
        if s is not None:
            src = label(L.T("Source:") + " " + s.source, "dim-label caption")
            src.set_margin_start(4)
            self.page.append(src)

    # ------------------------------------------------------------------ repair
    def build_repair(self, d):
        st = self.repair_states.setdefault(d.name, {"findings": None, "status": None, "status_cls": None, "surface": None})
        promises = "\n".join("•  " + x for x in (
            L.T("DiskBench does not delete, move or change your files, and it never formats or changes partitions."),
            L.T("Disk and file system checks are read-only; fixes that could touch your data are only suggested, never run automatically."),
            L.T("No data leaves the PC: DiskBench does not use the internet and does not upload anything. Official websites open in your browser only if you click them."),
            L.T("Firmware is never downloaded or installed: DiskBench only tells you whether an update is recommended and where to get it.")))
        self.page.append(vbox(label(L.T("Your files are safe"), "heading db-green"), label(promises, wrap=True), spacing=6, css="db-soft-ok"))
        if not self.priv.available:
            self.page.append(vbox(label(L.T("Without root access many checks and the surface scan are not available. Use \"Unlock\" in the sidebar."), "db-orange", wrap=True), css="db-soft-warn"))

        status = label(st["status"] or L.T("The check covers health, TRIM, file system (read-only), free space, alignment and firmware."), "dim-label", wrap=True)
        if st["status_cls"]:
            set_class(status, st["status_cls"])
        btn = Gtk.Button(label=L.T("Check again") if st["findings"] is not None else L.T("Start check"))
        btn.add_css_class("suggested-action")
        btn.add_css_class("pill")
        btn.set_valign(Gtk.Align.CENTER)
        head_text = vbox(label(L.T("Check and repair"), "db-h2"), status, spacing=4)
        head_text.set_hexpand(True)
        findings_box = vbox()
        self.page.append(card(hbox(head_text, btn, spacing=20), findings_box))
        if st["findings"]:
            for i, f in enumerate(st["findings"]):
                findings_box.append(self.finding_row(d, f, i == len(st["findings"]) - 1))

        def run_check(*_):
            if self.bench_running or self.busy:
                self.wait_msg()
                return
            self.set_busy(True)
            btn.set_sensitive(False)
            while (c := findings_box.get_first_child()) is not None:
                findings_box.remove(c)

            def work():
                lst, err = None, None
                try:
                    if self.demo:
                        time.sleep(0.6)
                        lst = Demo.findings(d)
                    else:
                        lst = R.analyze(d, self.priv, lambda m: ui(status.set_text, m))
                except Exception as e:
                    err = str(e)
                ui(done, lst, err)

            def done(lst, err):
                self.set_busy(False)
                btn.set_sensitive(True)
                btn.set_label(L.T("Check again"))
                if err:
                    status.set_text(L.T("The check failed:") + " " + err)
                    set_class(status, "db-red")
                    return
                probs = sum(1 for x in lst if x.level == R.PROBLEM)
                warns = sum(1 for x in lst if x.level == R.WARN)
                st["findings"] = lst
                st["status"] = L.F("Check completed at {0:HH:mm}  ·  problems: {1}  ·  warnings: {2}", __import__("datetime").datetime.now(), probs, warns)
                st["status_cls"] = "db-red" if probs else "db-orange" if warns else "db-green"
                status.set_text(st["status"])
                set_class(status, st["status_cls"])
                for i, f in enumerate(lst):
                    findings_box.append(self.finding_row(d, f, i == len(lst) - 1))
                mark = {R.OK: "OK", R.WARN: L.T("WARNING"), R.PROBLEM: L.T("PROBLEM"), R.INFO: "INFO"}
                self.add_maint(d, L.F("Check: problems {0}, warnings {1}", probs, warns),
                               ["[" + mark[x.level] + "] " + x.title + ("" if x.level == R.OK else " — " + x.detail) for x in lst])
            threading.Thread(target=work, daemon=True).start()
        btn.connect("clicked", run_check)

        # surface scan
        scan_btn = Gtk.Button(label=L.T("Start scan"))
        scan_btn.add_css_class("pill")
        scan_btn.set_valign(Gtk.Align.CENTER)
        desc = label(L.F("Reads the whole disk, from start to end, to find unreadable or very slow areas. It is read-only: it writes nothing and does not touch your files. On big or slow disks it can take a long time (about {0} at 300 MB/s); you can stop it whenever you want.",
                         L.duration(d.size / 300e6)), "dim-label", wrap=True)
        sh = vbox(label(L.T("Surface scan (read only)"), "db-h2"), desc, spacing=4)
        sh.set_hexpand(True)
        prog = Gtk.ProgressBar()
        prog.add_css_class("db-read")
        prog.set_visible(False)
        stats = label("", "dim-label caption", wrap=True)
        verdict = label("", wrap=True)
        self.page.append(card(hbox(sh, scan_btn, spacing=20), prog, stats, verdict))
        if st["surface"]:
            r = st["surface"]
            stats.set_text(R.surface_summary(r))
            verdict.set_text(R.surface_verdict(r))
            set_class(verdict, "db-red" if r.get("error") or r.get("bad_offsets") else "db-orange" if r["slow"] > 20 else "db-green")
        state = {"running": False, "cancel": False}

        def scan(*_):
            if state["running"]:
                state["cancel"] = True
                self.priv.cancel()
                scan_btn.set_sensitive(False)
                stats.set_text(L.T("Stopping..."))
                return
            if self.bench_running or self.busy:
                self.wait_msg()
                return
            if not self.priv.available:
                self.message("DiskBench", L.T("The scan needs root access: use \"Unlock\" in the sidebar."))
                return
            if d.health == 2:
                self.confirm("DiskBench", L.T("The disk is in CRITICAL condition: reading all of it puts it under stress and could make it worse.\n\nCopy your important data first. Start the scan anyway?"),
                             L.T("Start scan"), start, destructive=True)
                return
            start()

        def start():
            state["running"], state["cancel"] = True, False
            self.set_busy(True)
            scan_btn.set_label(L.T("Stop"))
            prog.set_visible(True)
            prog.set_fraction(0)
            verdict.set_text("")

            def work():
                final, err = None, None
                try:
                    gen = Demo.surface(d, lambda: state["cancel"]) if self.demo else \
                        self.priv.stream("surface", lambda: state["cancel"], path=d.path)
                    for ev in gen:
                        if ev["ev"] == "progress":
                            ui(progress, ev)
                        elif ev["ev"] == "finished":
                            final = ev
                except Exception as e:
                    err = str(e)
                ui(done, final, err)

            def progress(ev):
                frac = ev["read"] / max(1, ev["total"])
                prog.set_fraction(frac)
                secs = ev["seconds"]
                eta = secs / frac - secs if frac > 0.001 else 0
                stats.set_text(L.F("{0:0.0}%  ·  {1} of {2}  ·  {3:N0} MB/s  ·  unreadable areas {4}  ·  slow areas {5}  ·  about {6} left",
                                   frac * 100, L.bytes_dec(ev["read"]), L.bytes_dec(ev["total"]), ev["read"] / secs / 1e6 if secs > 0 else 0,
                                   ev["bad"], ev["slow"], L.duration(eta)))

            def done(final, err):
                state["running"] = False
                self.set_busy(False)
                scan_btn.set_sensitive(True)
                scan_btn.set_label(L.T("Start scan"))
                prog.set_visible(False)
                if err or final is None:
                    verdict.set_text(err or "?")
                    set_class(verdict, "db-red")
                    self.add_maint(d, L.T("Surface scan not run"), [err or "?"])
                    return
                st["surface"] = final
                stats.set_text(R.surface_summary(final))
                verdict.set_text(R.surface_verdict(final))
                bad = final.get("error") or final.get("bad_offsets")
                set_class(verdict, "db-red" if bad else "db-orange" if final["slow"] > 20 else "db-green")
                lines = [R.surface_summary(final), R.surface_verdict(final)]
                if final.get("bad_offsets"):
                    lines.append(L.T("Unreadable areas at:") + " " + ", ".join(L.bytes_dec(o) for o in final["bad_offsets"][:20]))
                self.add_maint(d, L.T("Surface scan (read only)"), lines)
            threading.Thread(target=work, daemon=True).start()
        scan_btn.connect("clicked", scan)

    def finding_row(self, d, f, last):
        dt = dot(LEVEL_DOT[f.level], 10)
        dt.set_valign(Gtk.Align.START)
        dt.set_margin_top(6)
        result = label("", "caption", wrap=True)
        result.set_visible(False)
        text = vbox(label(f.title, "heading", wrap=True), label(f.detail, "dim-label", wrap=True), result, spacing=3)
        text.set_hexpand(True)
        buttons = vbox(spacing=6)
        buttons.set_valign(Gtk.Align.CENTER)
        if f.action is not None:
            b = Gtk.Button(label=f.action.label)
            b.add_css_class("pill")
            if not self.priv.available:
                b.set_sensitive(False)
                b.set_tooltip_text(L.T("Needs root access."))
            act = f.action

            def run(*_):
                if self.bench_running or self.busy:
                    self.wait_msg()
                    return

                def go():
                    self.set_busy(True)
                    b.set_sensitive(False)
                    result.set_visible(True)
                    result.set_text(L.T("Working..."))
                    set_class(result, "dim-label")

                    def work():
                        try:
                            if self.demo:
                                time.sleep(0.9)
                                msg = L.T("Done (demo: nothing was changed).")
                            else:
                                out = self.priv.call(act.cmd, **act.args)
                                msg = out if isinstance(out, str) and out != "ok" else L.T("Done.")
                            ok = True
                        except Exception as e:
                            msg, ok = L.T("Failed:") + " " + str(e), False
                        ui(done, msg, ok)

                    def done(msg, ok):
                        self.set_busy(False)
                        b.set_sensitive(not ok)
                        result.set_text(msg)
                        set_class(result, "db-green" if ok else "db-red")
                        self.add_maint(d, act.label + " — " + (L.T("done") if ok else L.T("failed")), [msg])
                    threading.Thread(target=work, daemon=True).start()
                self.confirm(act.label, act.confirm + "\n\n" + L.T("Do you want to continue?"), act.label, go)
            b.connect("clicked", run)
            buttons.append(b)
        if f.link:
            lb = Gtk.LinkButton(uri=f.link, label=f.link_label or L.T("Official website"))
            lb.set_tooltip_text(f.link + "  (" + L.T("opens in the browser; DiskBench sends no data") + ")")
            buttons.append(lb)
        row = hbox(dt, text, buttons, spacing=14)
        row.set_margin_top(12)
        row.set_margin_bottom(12)
        w = vbox(row)
        if not last:
            w.add_css_class("db-row-sep")
        return w

    def set_busy(self, busy):
        self.busy = busy
        self.disk_list.set_sensitive(not busy and not self.bench_running)
        self.refresh_btn.set_sensitive(not busy and not self.bench_running)
        self.prefs.set_sensitive(not busy and not self.bench_running)

    def add_maint(self, d, title, lines):
        self.maint.append(Rep.MaintEntry(d, title, lines))
        self.write_report()

    # ------------------------------------------------------------------ benchmark
    def bench_target(self, d):
        """(folder for the test file, volume) on the disk chosen on the left, or (None, reason)"""
        vols = [v for v in d.volumes if v.total > 0 and not v.mountpoint.startswith("/boot") and v.fstype not in ("vfat", "squashfs")]
        if not vols:
            return None, L.T("This disk has no mounted file system, so it cannot be tested. Mount one of its partitions (for example by opening it in the file manager) and press \"Refresh disks\".")
        if self.priv.available:
            v = max(vols, key=lambda x: x.free)
            return v.mountpoint, v
        home = os.path.expanduser("~")
        usable = []
        for v in vols:
            if os.access(v.mountpoint, os.W_OK):
                usable.append((v.mountpoint, v))
            else:
                try:
                    if os.stat(home).st_dev == os.stat(v.mountpoint).st_dev:
                        cache = os.path.join(os.environ.get("XDG_CACHE_HOME") or os.path.join(home, ".cache"), "diskbench")
                        usable.append((cache, v))
                except OSError:
                    pass
        if not usable:
            return None, L.T("DiskBench cannot write a test file on this disk without root access. Use \"Unlock\" in the sidebar.")
        return max(usable, key=lambda x: x[1].free)

    def seg(self, labels, values, current):
        box = hbox(css="linked")
        buttons = []
        first = None
        for text, val in zip(labels, values):
            t = Gtk.ToggleButton(label=text)
            if first is None:
                first = t
            else:
                t.set_group(first)
            t.set_active(val == current)
            t.value = val
            buttons.append(t)
            box.append(t)
        return box, buttons

    @staticmethod
    def picked(buttons, default):
        for b in buttons:
            if b.get_active():
                return b.value
        return default

    def build_bench(self, d):
        st = self.bench_states.get(d.name)
        if st is None:
            st = self.bench_states[d.name] = BenchState()
            st.profile = "nvme" if d.is_nvme else "default"
            st.read_only = d.health == 2
        folder, vol = self.bench_target(d)
        self.bench_dir = folder
        if folder:
            self.header(d.model, L.F("Speed test  ·  disk {0}  ·  on {1}  ·  {2} free", d.name, vol.mountpoint, L.bytes_dec(vol.free)))
        else:
            self.header(d.model, vol)
        prev = getattr(self, "bench_opts", {})
        size_box, self.size_b = self.seg(["256 MB", "1 GB", "4 GB", "16 GB"], [256 << 20, 1 << 30, 4 << 30, 16 << 30], prev.get("file_size", 1 << 30))
        runs_box, self.runs_b = self.seg(["1", "3", "5", "9"], [1, 3, 5, 9], prev.get("runs", 5))
        time_box, self.time_b = self.seg(["3 s", "5 s", "10 s"], [3, 5, 10], prev.get("seconds", 5))
        prof_box, self.prof_b = self.seg([L.T("Standard"), "NVMe"], ["default", "nvme"], st.profile)
        self.ro_switch = Gtk.Switch(active=bool(st.read_only))
        self.ro_switch.set_halign(Gtk.Align.START)
        for b in self.prof_b:
            b.connect("toggled", lambda *_: self.bench_settings_changed(d))
        self.ro_switch.connect("notify::active", lambda *_: self.bench_settings_changed(d))

        g = Gtk.Grid(column_spacing=18, row_spacing=6)
        rows = [(L.T("Test file"), size_box, L.T("The bigger the file, the less the disk's internal cache matters. 1 GB is fine almost always.")),
                (L.T("Runs"), runs_box, L.T("How many times each test is repeated: the best result is kept.")),
                (L.T("Duration"), time_box, None),
                (L.T("Profile"), prof_box, L.T("Standard: the 4 classic CrystalDiskMark tests, fine for any disk. NVMe: deeper queues and 16 threads to push fast NVMe SSDs (on USB disks or HDDs it slows the PC down a lot). It is picked automatically for the selected disk.")),
                (L.T("Read only"), self.ro_switch, L.T("On: the disk is only read and nothing is written (apart from the initial test file). Useful for critical disks or disks you do not want to stress. It turns on by itself for critical disks."))]
        r = 0
        for name, ctl, hint in rows:
            lb = label(name, "dim-label")
            lb.set_size_request(120, -1)
            ctl.set_halign(Gtk.Align.START)
            g.attach(lb, 0, r, 1, 1)
            g.attach(ctl, 1, r, 1, 1)
            r += 1
            if hint:
                h = label(hint, "dim-label caption", wrap=True)
                h.set_margin_bottom(8)
                h.set_max_width_chars(70)
                g.attach(h, 1, r, 1, 1)
                r += 1
            else:
                g.attach(Gtk.Box(margin_bottom=8), 1, r, 1, 1)
                r += 1
        g.set_hexpand(True)
        self.bench_controls = g
        self.start_btn = Gtk.Button(label=L.T("Start"))
        self.start_btn.add_css_class("suggested-action")
        self.start_btn.add_css_class("pill")
        self.start_btn.set_size_request(170, 44)
        self.start_btn.set_sensitive(bool(folder))
        self.start_btn.connect("clicked", lambda *_: self.start_or_stop())
        hint = label(L.T("A temporary file is created and deleted at the end. The data already on the disk is not touched."), "dim-label caption", wrap=True, xalign=0.5)
        hint.set_justify(Gtk.Justification.CENTER)
        hint.set_max_width_chars(26)
        start_col = vbox(self.start_btn, hint, spacing=12)
        start_col.set_valign(Gtk.Align.CENTER)
        self.page.append(card(hbox(g, start_col, spacing=24)))

        self.status = label(st.status, "heading " + (st.status_cls or ""), wrap=True)
        self.live = label(st.live, "heading " + (st.live_cls or ""), wrap=True)
        self.live.set_visible(bool(st.live))
        self.prog = Gtk.ProgressBar()
        self.prog.add_css_class("db-read")
        self.prog.set_visible(False)
        sp = vbox(self.status, self.live, self.prog, spacing=6)
        sp.set_margin_start(4)
        sp.set_margin_bottom(18)
        self.page.append(sp)

        e = expect(d)
        if e is not None:
            link = Gtk.LinkButton(uri=search_url(d), label=L.T("Search specs online"))
            link.set_halign(Gtk.Align.START)
            link.set_tooltip_text(L.T("Opens the browser and searches for the model name only. The serial number and your data are not sent."))
            self.page.append(vbox(label(L.T("Expected speed"), "heading db-accent"), label(e.text, wrap=True),
                                  label(L.T("During the test, the deep-queue sequential results are compared live with these values.") if e.exp_read > 0
                                        else L.T("Without a reference value the live comparison is not available."), "dim-label caption", wrap=True),
                                  link, spacing=4, css="db-soft-accent"))
        self.verdict_host = vbox()
        self.page.append(self.verdict_host)
        self.results_host = vbox()
        self.page.append(self.results_host)
        engine = B.fio_version()
        foot = L.T("1 MB/s = 1,000,000 bytes/s  ·  the value shown is the best run  ·  system cache bypassed (O_DIRECT)  ·  random, incompressible data") + \
            "  ·  " + (L.F("engine: {0}", engine) if engine else L.T("engine: built-in (install fio for more precise results)"))
        fl = label(foot, "dim-label caption", wrap=True)
        fl.set_margin_start(4)
        self.page.append(fl)
        self.render_results(d, st)

    def bench_settings_changed(self, d):
        if self.bench_running:
            return
        st = self.bench_states[d.name]
        st.profile = self.picked(self.prof_b, "default")
        st.read_only = self.ro_switch.get_active()
        st.results, st.notes, st.verdict = {}, {}, None
        self.render_results(d, st)

    def render_results(self, d, st):
        while (c := self.verdict_host.get_first_child()) is not None:
            self.verdict_host.remove(c)
        while (c := self.results_host.get_first_child()) is not None:
            self.results_host.remove(c)
        if st.verdict:
            self.verdict_host.append(vbox(label(L.T("Verdict"), "heading " + ("db-orange" if st.verdict_warn else "db-accent")),
                                          label(st.verdict, wrap=True), spacing=4,
                                          css="db-soft-warn" if st.verdict_warn else "db-soft-accent"))
        specs = B.profile(st.profile)
        self.cells = {}
        g = Gtk.Grid(column_spacing=30)
        g.attach(hbox(dot("blue"), label(L.T("Read"), "heading dim-label"), spacing=8), 1, 0, 1, 1)
        g.attach(hbox(dot("indigo"), label(L.T("Write"), "heading dim-label"), spacing=8), 2, 0, 1, 1)
        for ti, sp in enumerate(specs, start=0):
            row = ti + 1
            desc = L.F("Sequential  ·  block {0}  ·  queue {1}  ·  {2} thread(s)" if sp.seq else "Random  ·  block {0}  ·  queue {1}  ·  {2} thread(s)",
                       L.bytes_short(sp.block), sp.queue, sp.threads)
            lab = vbox(label(sp.label, "db-h2"), label(desc, "dim-label caption", wrap=True), spacing=3)
            lab.set_size_request(260, -1)
            lab.set_valign(Gtk.Align.CENTER)
            lab.set_margin_top(14)
            lab.set_margin_bottom(14)
            sep = Gtk.Separator()
            g.attach(sep, 0, row * 2 - 1, 3, 1)
            g.attach(lab, 0, row * 2, 1, 1)
            for w in (False, True):
                c = Cell(w, st.read_only)
                self.cells[(ti, w)] = c
                g.attach(c.box, 2 if w else 1, row * 2, 1, 1)
                tr = st.results.get((ti, w))
                if tr is not None:
                    self.fill_cell(c, tr, final=True)
                note = st.notes.get((ti, w))
                if note:
                    c.note.set_text(note[0])
                    set_class(c.note, note[1])
                    c.note.set_visible(True)
        self.results_host.append(card(g))

    def fill_cell(self, c, tr, final):
        b = tr.best
        if tr.error:
            c.value.set_text(L.T("Error"))
            set_class(c.value, "db-red")
            c.sub.set_text(tr.error)
            set_class(c.sub, "db-red")
        elif b is not None:
            c.value.set_text(L.number(b.mbps, 2))
            c.bar.set_fraction(log_frac(b.mbps))
            if final:
                c.sub.set_text(L.F("{0:N0} IOPS  ·  latency {1}", b.iops, L.us(b.lat_avg)))
        elif final:
            c.value.set_text("—")
            c.sub.set_text(L.T("stopped"))

    def start_or_stop(self):
        if self.bench_running:
            self.bench_cancel = True
            self.priv.cancel()
            self.start_btn.set_sensitive(False)
            self.status.set_text(L.T("Stopping..."))
            return
        if self.busy:
            self.wait_msg()
            return
        d = self.sel
        folder = self.bench_dir
        if d is None or not folder:
            return
        o = {"dir": folder, "file_size": self.picked(self.size_b, 1 << 30), "runs": self.picked(self.runs_b, 5),
             "seconds": self.picked(self.time_b, 5), "pause": 2, "profile": self.picked(self.prof_b, "default"),
             "read_only": self.ro_switch.get_active()}
        self.bench_opts = o
        if not self.demo:
            if not self.priv.available:
                os.makedirs(folder, exist_ok=True)
            err = B.check_space(folder, o["file_size"])
            if err:
                self.status.set_text(L.F("Cannot start the test: not enough free space on {0}", folder))
                set_class(self.status, "db-red")
                self.message(L.T("not enough space"), err)
                return
        checks = []
        if o["profile"] == "nvme" and not d.is_nvme:
            checks.append(L.T("The NVMe profile uses 16 threads with queue depth 32: on USB, SATA or HDD disks it can slow the PC down a lot for the whole test.\n\nThe Standard profile is recommended for this disk. Continue anyway?"))
        if d.health == 2:
            checks.append(L.T("The disk is in CRITICAL condition. A benchmark with writes could make it worse.\n\nContinue anyway?"))

        def ask(i):
            if i >= len(checks):
                self.run_bench(d, o)
                return
            self.confirm("DiskBench", checks[i], L.T("Start"), lambda: ask(i + 1), destructive=True)
        ask(0)

    def run_bench(self, d, o):
        st = self.bench_states[d.name]
        st.results, st.notes, st.verdict = {}, {}, None
        st.profile, st.read_only = o["profile"], o["read_only"]
        self.render_results(d, st)
        specs = B.profile(o["profile"])
        self.bench_running, self.bench_cancel = True, False
        self.close_after_bench = False
        self.bench_controls.set_sensitive(False)
        self.disk_list.set_sensitive(False)
        self.refresh_btn.set_sensitive(False)
        self.prefs.set_sensitive(False)
        self.start_btn.set_label(L.T("Stop"))
        self.start_btn.remove_css_class("suggested-action")
        self.start_btn.add_css_class("destructive-action")
        self.status.set_text(L.T("Preparing the test file..."))
        set_class(self.status, "dim-label")
        self.live.set_visible(False)
        phases = 1 if o["read_only"] else 2
        total = len(specs) * phases * o["runs"] + 1
        self.prog.set_visible(True)
        self.prog.set_fraction(0)
        started = time.time()
        exp = expect(d)
        done_runs = [0]

        def on_event(ev):
            k = ev["ev"]
            if k == "prepare":
                self.prog.set_fraction(ev["p"] / total)
                self.status.set_text(L.F("Preparing the test file on {0}  ·  {1:0}%", o["dir"], ev["p"] * 100))
            elif k == "run_started":
                key = (ev["t"], ev["w"])
                tr = st.results.setdefault(key, B.TestResult(specs[ev["t"]], ev["w"]))
                c = self.cells.get(key)
                if c:
                    set_class(c.value, "db-accent")
                    if not tr.runs:
                        c.value.set_text("···")
                    c.sub.set_text(L.F("Run {0} of {1}...", ev["i"] + 1, o["runs"]))
                self.status.set_text(tr.spec.label + "  ·  " + (L.T("write") if ev["w"] else L.T("read")) + "  ·  " + L.F("run {0} of {1}", ev["i"] + 1, o["runs"]))
            elif k == "run_done":
                key = (ev["t"], ev["w"])
                tr = st.results[key]
                run = B.Run(ev["res"])
                tr.runs.append(run)
                done_runs[0] += 1
                self.prog.set_fraction(min(1.0, (done_runs[0] + 1) / total))
                c = self.cells.get(key)
                if c:
                    self.fill_cell(c, tr, final=False)
                    self.live_compare(st, key, tr, run, exp, c)
            elif k == "test_done":
                key = (ev["t"], ev["w"])
                tr = st.results.setdefault(key, B.TestResult(specs[ev["t"]], ev["w"]))
                tr.error = ev.get("error")
                c = self.cells.get(key)
                if c:
                    set_class(c.value, None)
                    self.fill_cell(c, tr, final=True)
            elif k == "finished":
                self.bench_finished(d, o, st, ev, time.time() - started, exp)

        def work():
            last = None
            try:
                if self.demo:
                    gen = Demo.bench(o, d, lambda: self.bench_cancel)
                elif self.priv.available:
                    gen = self.priv.stream("bench", lambda: self.bench_cancel, **o)
                else:
                    gen = B.run_all(o, lambda: self.bench_cancel)
                for ev in gen:
                    if ev["ev"] == "finished":
                        last = ev
                    else:
                        ui(on_event, ev)
            except Exception as e:
                last = {"ev": "finished", "failure": str(e), "engine": ""}
            ui(on_event, last or {"ev": "finished", "failure": None, "engine": ""})
        threading.Thread(target=work, daemon=True).start()

    def live_compare(self, st, key, tr, run, exp, c):
        notes = []
        level = -1
        best = tr.best.mbps
        if exp is not None and tr.spec.reference:
            e = exp.exp_write if tr.write else exp.exp_read
            if e > 0:
                j, lv = judge(best, e, tr.write)
                level = lv
                line = L.F("{0:0}% of expected (~{1:N0} MB/s)  ·  {2}", best / e * 100, e, j)
                notes.append(line)
                self.live.set_text((L.T("Sequential write") if tr.write else L.T("Sequential read")) + ": " + L.number(best) + " MB/s  ·  " + line)
                set_class(self.live, ["db-green", "db-orange", "db-red"][lv])
                self.live.set_visible(True)
                st.live, st.live_cls = self.live.get_text(), ["db-green", "db-orange", "db-red"][lv]
        if len(tr.runs) >= 2:
            first = tr.runs[0].mbps
            if tr.write and run.mbps < first * 0.6:
                notes.append(L.T("writing slows down: disk cache full or overheating"))
                level = max(level, 1)
            elif run.mbps < best * 0.6:
                notes.append(L.T("speed is unstable from one run to the next"))
                level = max(level, 1)
        if run.lat_max > 2e6:
            notes.append(L.F("stalls up to {0}: the disk paused for a moment", L.us(run.lat_max)))
            level = max(level, 1)
        if not notes:
            return
        cls = {0: "db-green", 1: "db-orange", 2: "db-red"}.get(level, "dim-label")
        c.note.set_text("  ·  ".join(notes))
        set_class(c.note, cls)
        c.note.set_visible(True)
        st.notes[key] = ("  ·  ".join(notes), cls)

    def bench_finished(self, d, o, st, ev, elapsed, exp):
        self.bench_running = False
        self.bench_controls.set_sensitive(True)
        self.disk_list.set_sensitive(True)
        self.refresh_btn.set_sensitive(True)
        self.prefs.set_sensitive(True)
        self.start_btn.set_sensitive(True)
        self.start_btn.set_label(L.T("Start"))
        self.start_btn.remove_css_class("destructive-action")
        self.start_btn.add_css_class("suggested-action")
        self.prog.set_visible(False)
        cancelled = bool(ev.get("cancelled")) or self.bench_cancel
        resets = ev.get("resets") or 0
        specs = B.profile(o["profile"])
        ordered = [st.results[(t, w)] for w in (False, True) for t in range(len(specs)) if (t, w) in st.results]
        failure = ev.get("failure")
        sess = Rep.BenchSession(o, d, ordered, failure, cancelled, resets, ev.get("engine", ""))
        if failure:
            if ordered or True:
                self.sessions.append(sess)
                self.write_report()
            st.status, st.status_cls = failure.split("\n")[0], "db-red"
            self.status.set_text(st.status)
            set_class(self.status, "db-red")
            self.message(L.T("test stopped"), failure + "\n\n" + L.T("The result was saved in the report. Reconnect the disk and press \"Refresh disks\" before trying again."))
        elif ordered:
            self.sessions.append(sess)
            self.write_report()
            if exp is not None and exp.exp_read > 0:
                parts, worst = [], 0
                for w in (False, True):
                    tr = next((x for x in ordered if x.spec.reference and x.write == w and x.best), None)
                    if tr is None:
                        continue
                    e = exp.exp_write if w else exp.exp_read
                    j, lv = judge(tr.best.mbps, e, w)
                    worst = max(worst, lv)
                    parts.append(L.F("Write {0:N0} MB/s ({1:0}% of expected, {2})" if w else "Read {0:N0} MB/s ({1:0}% of expected, {2})", tr.best.mbps, tr.best.mbps / e * 100, j))
                if parts:
                    st.live, st.live_cls = "  ·  ".join(parts), ["db-green", "db-orange", "db-red"][worst]
                    self.live.set_text(st.live)
                    set_class(self.live, st.live_cls)
                    self.live.set_visible(True)
            v = Rep.rating(sess)
            if v:
                st.verdict = v
                st.verdict_warn = L.T("WARNING") in v or "UASP" in v or L.T("below expectations") in v
                self.render_results(d, st)
            mins, secs = int(elapsed // 60), int(elapsed % 60)
            st.status = (L.T("Stopped") if cancelled else L.T("Completed")) + " " + L.F("in {0} min {1:00} s", mins, secs) + \
                ("  ·  " + L.F("WARNING: {0} USB/disk connection resets", resets) if resets else "") + \
                ("" if self.demo else "  ·  " + L.T("results saved in the report"))
            st.status_cls = "db-orange" if cancelled or resets else "db-green"
            self.status.set_text(st.status)
            set_class(self.status, st.status_cls)
            if resets:
                self.message(L.T("unstable connection"), Rep.reset_text(resets))
        else:
            st.status, st.status_cls = L.T("Stopped"), "db-orange"
            self.status.set_text(st.status)
            set_class(self.status, "db-orange")
        if getattr(self, "close_after_bench", False):
            self.priv.close()
            self.win.destroy()
            return
        if getattr(self, "refresh_later", False) or failure:
            self.refresh_later = False
            self.schedule_refresh()

    # ------------------------------------------------------------------ report
    def write_report(self):
        if self.demo:
            return      # the demo never writes files
        disks, sessions, maint, path, root = list(self.disks), list(self.sessions), list(self.maint), self.report_path, self.priv.available

        def work():
            with self.report_lock:
                try:
                    Rep.write(path, root, disks, sessions, maint)
                except Exception:
                    pass
        threading.Thread(target=work, daemon=True).start()

    def open_report(self):
        if not self.demo and os.path.exists(self.report_path):
            open_uri(Gio.File.new_for_path(self.report_path).get_uri())

    def open_folder(self):
        if self.demo:
            return
        folder = os.path.dirname(self.report_path)
        os.makedirs(folder, exist_ok=True)
        open_uri(Gio.File.new_for_path(folder).get_uri())

    # ------------------------------------------------------------------ screenshots (demo mode, for the README)
    def snapshot(self, path):
        w = self.win
        width, height = w.get_width(), w.get_height()
        paintable = Gtk.WidgetPaintable.new(w)
        snap = Gtk.Snapshot.new()
        paintable.snapshot(snap, width, height)
        node = snap.to_node()
        if node is None:
            return False
        renderer = w.get_native().get_renderer()
        rect = Graphene.Rect()
        rect.init(0, 0, width, height)
        tex = renderer.render_texture(node, rect)
        tex.save_to_png(path)
        return True


def apply_css():
    p = Gtk.CssProvider()
    if hasattr(p, "load_from_string"):
        p.load_from_string(CSS)
    else:
        p.load_from_data(CSS.encode())
    Gtk.StyleContext.add_provider_for_display(Gdk.Display.get_default(), p, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)


def run(opts):
    Adw.init()
    app = Adw.Application(application_id=APP_ID if not opts.demo else APP_ID + ".Demo",
                          flags=Gio.ApplicationFlags.NON_UNIQUE if opts.demo else Gio.ApplicationFlags.FLAGS_NONE)
    holder = {}

    def activate(a):
        if "w" in holder:
            holder["w"].win.present()
            return
        here = os.path.dirname(os.path.abspath(__file__))
        theme = Gtk.IconTheme.get_for_display(Gdk.Display.get_default())
        theme.add_search_path(os.path.join(here, "data", "icons"))
        apply_css()
        sm = Adw.StyleManager.get_default()
        t = opts.theme or L.Settings.theme
        if t == "dark":
            sm.set_color_scheme(Adw.ColorScheme.FORCE_DARK)
        elif t == "light":
            sm.set_color_scheme(Adw.ColorScheme.FORCE_LIGHT)
        w = MainWindow(a, opts)
        holder["w"] = w
        if opts.screenshot:
            def step1():
                if opts.disk is not None and 0 <= opts.disk < len(w.disks):
                    w.disk_list.select_row(w.disk_list.get_row_at_index(opts.disk))
                GLib.timeout_add(600, step2)
                return False

            def step2():
                if opts.click == "start" and w.tab == "bench":
                    w.start_or_stop()
                elif opts.click in ("check", "scan") and w.tab == "repair":
                    target = L.T("Start check") if opts.click == "check" else L.T("Start scan")
                    btn = _find_button(w.page, target)
                    if btn:
                        btn.emit("clicked")
                GLib.timeout_add(int((opts.wait or 1) * 1000), step3)
                return False

            def step3():
                if opts.scroll:
                    adj = w.scroll.get_vadjustment()
                    adj.set_value(adj.get_upper() * opts.scroll)
                GLib.timeout_add(500, step4)
                return False

            def step4():
                w.snapshot(opts.screenshot)
                print("saved", opts.screenshot)
                a.quit()
                return False
            GLib.timeout_add(1200, step1)

    app.connect("activate", activate)
    app.run([])


def _find_button(widget, text):
    child = widget.get_first_child()
    while child is not None:
        if isinstance(child, Gtk.Button) and child.get_label() == text:
            return child
        found = _find_button(child, text)
        if found:
            return found
        child = child.get_next_sibling()
    return None
