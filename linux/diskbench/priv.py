# Access to root-only operations. If DiskBench already runs as root they run in-process; otherwise
# "Unlock" starts diskbench/helper.py through pkexec once, and every request goes to it.
import json
import os
import shutil
import subprocess
import sys
import threading

from . import loc as L

HELPER = os.path.join(os.path.dirname(os.path.abspath(__file__)), "helper.py")


class Priv:
    def __init__(self):
        self.root = os.geteuid() == 0
        self.proc = None
        self.lock = threading.Lock()
        self.next_id = 0

    @property
    def available(self):
        return self.root or (self.proc is not None and self.proc.poll() is None)

    @staticmethod
    def can_unlock():
        return shutil.which("pkexec") is not None

    def unlock(self):
        """returns None if it worked, otherwise a message for the user"""
        if self.available:
            return None
        pk = shutil.which("pkexec")
        if not pk:
            return L.T("pkexec is not available. Close DiskBench and start it from a terminal with:  sudo diskbench")
        python = os.path.realpath(sys.executable or "/usr/bin/python3")
        cmd = [pk, python, HELPER]
        # installed package: a root-owned launcher with its own polkit message (see diskbench.policy)
        launcher = os.path.join(os.path.dirname(os.path.dirname(HELPER)), "diskbench-helper")
        try:
            st = os.stat(launcher)
            if st.st_uid == 0 and not (st.st_mode & 0o022):
                cmd = [pk, launcher]
        except OSError:
            pass
        try:
            self.proc = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                         stderr=subprocess.DEVNULL, text=True, bufsize=1)
            first = self.proc.stdout.readline()
            if json.loads(first or "{}").get("ready"):
                return None
        except Exception:
            pass
        self.close()
        return L.T("Root access was not granted.")

    def close(self):
        p, self.proc = self.proc, None
        if p is not None:
            try:
                p.stdin.close()
                p.wait(timeout=3)
            except Exception:
                try:
                    p.kill()
                except Exception:
                    pass

    def cancel(self):
        if self.proc is not None and self.proc.poll() is None:
            try:
                self.proc.stdin.write(json.dumps({"cmd": "cancel"}) + "\n")
                self.proc.stdin.flush()
            except Exception:
                pass

    def _send(self, cmd, args):
        self.next_id += 1
        self.proc.stdin.write(json.dumps({"id": self.next_id, "cmd": cmd, "args": args, "lang": L.Lang}) + "\n")
        self.proc.stdin.flush()

    def _read(self):
        line = self.proc.stdout.readline()
        if not line:
            self.proc = None
            raise RuntimeError(L.T("The root helper stopped. Press \"Unlock\" again."))
        return json.loads(line)

    def call(self, cmd, **args):
        """single answer"""
        if self.root:
            from . import helper
            return helper.handle(cmd, args, lambda: False)
        if not self.available:
            raise PermissionError("root")
        with self.lock:
            self._send(cmd, args)
            while True:
                m = self._read()
                if "error" in m:
                    raise RuntimeError(m["error"])
                if m.get("done"):
                    return m.get("result")

    def stream(self, cmd, cancelled, **args):
        """yields the events of a long operation (bench, surface)"""
        if self.root:
            from . import helper
            yield from helper.handle(cmd, args, cancelled)
            return
        if not self.available:
            raise PermissionError("root")
        with self.lock:
            self._send(cmd, args)
            sent_cancel = False
            while True:
                if cancelled() and not sent_cancel:
                    self.cancel()
                    sent_cancel = True
                m = self._read()
                if "error" in m:
                    raise RuntimeError(m["error"])
                if m.get("done"):
                    return
                if "event" in m:
                    yield m["event"]
                    if cancelled() and not sent_cancel:
                        self.cancel()
                        sent_cancel = True

    def read_smart(self, path, usb):
        """(smartctl json | None, note | None)"""
        try:
            data, note = self.call("smart", path=path, usb=usb)
            return data, note
        except PermissionError:
            return None, None
        except Exception as e:
            return None, L.T("SMART read error:") + " " + str(e)
