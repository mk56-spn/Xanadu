#!/usr/bin/env python3
"""An MCP server that uses Xanadu's exes as a person does: real mouse and keys in, screenshots and errors out.

A thin wrapper over the control socket every Debug exe listens on (HostCore/Control). It speaks MCP's stdio transport
(a line of JSON a message) with nothing installed. See Tools/UiMcp/README.md.
"""
import base64, json, os, re, signal, socket, subprocess, sys, tempfile, time

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
HOME = os.path.expanduser("~/.cache/xanadu/ui-mcp")
# A build of its own: writing over the one the user has open can crash it.
BUILD = os.path.join(ROOT, "artifacts", "mcp")
APPS = {
    "shaders": ("Tools/Shaders", "Xanadu.ShaderTool"),
    "game": ("Game/Host", "Xanadu.Host"),
    "level-editor": ("Tools/LevelEditor", "Xanadu.LevelEditor"),
    "showcase": ("UI/Showcase", "Xanadu.Ui.Showcase"),
    "devtools": ("Tools/DevTools", "Xanadu.DevTools"),
}
ANSWER_SECONDS = 60
READY_SECONDS = 180
# Said by every run, about nothing being used here.
NOISE = ("Exceeded max update time", "spine sounds: none")


class Trouble(Exception):
    """Something the caller is told instead of an answer."""


class App:
    """The exe being used: one this server launched (process set), or one that was already running."""

    def __init__(self, pid, path, process=None, output=None):
        self.pid, self.path, self.process, self.output = pid, path, process, output
        self.since, self.faults_from = 0, time.time()
        self.stopped = None  # why it can't be used any more

    def ask(self, steps=None, picture=False, part=None, quit=False, seconds=ANSWER_SECONDS):
        """Has it do the steps; (its reply, the picture's bytes or None)."""
        if self.stopped:
            raise Trouble(f"{self.stopped}\nIt isn't started again by itself: launch or attach once the cause is known.")
        shot = None
        if picture:
            handle, shot = tempfile.mkstemp(suffix=".png", dir=HOME)
            os.close(handle)
        try:
            with socket.socket(socket.AF_UNIX) as line:
                line.settimeout(seconds)
                line.connect(self.path)
                line.sendall(json.dumps({"steps": steps or [], "shot": shot, "part": part, "since": self.since, "quit": quit}).encode() + b"\n")
                said = b""
                while more := line.recv(1 << 16):
                    said += more
            if not said:
                raise ConnectionError("it closed the connection without an answer")
            reply = json.loads(said)
            if reply["lost"]:
                self.stopped = f"GPU DEVICE LOST: {reply['lost']}"
                raise Trouble(self.report(reply))
            if reply["error"]:
                raise Trouble(self.report(reply))
            self.since = reply["next"]
            return reply, open(shot, "rb").read() if shot else None
        except TimeoutError:
            # Not stopped: a long wait or a compile may still finish.
            raise Trouble(f"No answer in {seconds} s: it is hung, or still busy.\n{self.faults()}{self.tail()}")
        except OSError as error:
            time.sleep(0.5)
            code = self.process.poll() if self.process else None
            self.stopped = f"The exe (pid {self.pid}) is gone: {error}" + (f"; exit code {code}" if code is not None else "")
            raise Trouble(f"{self.stopped}\n{self.faults()}{self.tail()}")
        finally:
            if shot:
                os.unlink(shot)

    def report(self, reply):
        """What went wrong or was said since the last answer, worst first."""
        parts = []
        if reply["lost"]:
            parts.append(self.stopped)
        if reply["error"]:
            parts.append(f"ERROR: {reply['error']}")
        parts.append(self.faults())
        if reply["loading"]:
            parts.append(f"Not ready: {reply['loading']}")
        done, total = reply["building"]
        if done < total:
            parts.append(f"Shaders still building: {done} of {total}")
        if said := [line[:400] for line in reply["log"] if not any(noise in line for noise in NOISE)]:
            parts.append("Console:\n" + "\n".join(said[-60:]))
        return "\n".join(part.rstrip() for part in parts if part)

    def faults(self):
        """The graphics driver's faults since the last look, from the kernel's log, whichever process had them."""
        since, self.faults_from = self.faults_from, time.time()
        try:
            log = subprocess.run(["journalctl", "-k", "--no-pager", "-o", "cat", "--since", f"@{since:.0f}"],
                                 capture_output=True, text=True, timeout=5).stdout
        except (OSError, subprocess.TimeoutExpired):
            return ""
        lines = [line[:300] for line in log.splitlines() if "Xid" in line]
        if not lines:
            return ""
        whose = "this exe" if any(re.search(rf"pid='?{self.pid}\b", line) for line in lines) else "another process"
        return f"GPU FAULT ({whose}):\n" + "\n".join(lines[:8]) + "\n"

    def tail(self):
        if not self.output:
            return ""
        with open(self.output, errors="replace") as output:
            return "Last output:\n" + "".join(output.readlines()[-40:])


current = None


def sockets():
    """The running exes that listen, as (pid, name, socket path)."""
    homes = [os.environ.get("XDG_RUNTIME_DIR"), f"/run/user/{os.getuid()}", os.path.expanduser("~/.cache")]
    found = {}
    for home in filter(None, homes):
        folder = os.path.join(home, "xanadu")
        for name in os.listdir(folder) if os.path.isdir(folder) else []:
            named = re.fullmatch(r"(.+)-(\d+)\.sock", name)
            if named and os.path.exists(f"/proc/{named[2]}"):
                found[int(named[2])] = (named[1], os.path.join(folder, name))
    return [(pid, name, path) for pid, (name, path) in sorted(found.items())]


def launch(app="shaders", args=(), private=True):
    global current
    if app not in APPS:
        raise Trouble(f"No exe is called {app}: {', '.join(APPS)}")
    if current and current.process and current.process.poll() is None:
        raise Trouble(f"{current.output} is still running (pid {current.pid}): close it first. One at a time, so a GPU fault has one suspect.")
    project, name = APPS[app]
    os.makedirs(HOME, exist_ok=True)
    built = subprocess.run(["dotnet", "build", project, "--artifacts-path", BUILD, "-v", "q", "-nologo"], cwd=ROOT, capture_output=True, text=True)
    if built.returncode:
        errors = sorted({line.strip() for line in built.stdout.splitlines() if ": error" in line})
        raise Trouble("It doesn't build:\n" + "\n".join(errors[:20] or [built.stdout[-2000:]]))
    environment = {**os.environ, "XANADU_HIDDEN": "1"}
    if private:
        environment["XDG_DATA_HOME"] = os.path.join(HOME, "data")
        os.makedirs(environment["XDG_DATA_HOME"], exist_ok=True)
    output = os.path.join(HOME, f"{app}.log")
    with open(output, "w") as log:
        process = subprocess.Popen([os.path.join(BUILD, "bin", name, "debug", name), *args], cwd=ROOT, env=environment,
                                   stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT)
    current = App(process.pid, None, process, output)
    until = time.time() + READY_SECONDS
    while time.time() < until:
        path = next((path for pid, _, path in sockets() if pid == process.pid), None)
        if path:
            current.path = path
            reply, _ = current.ask()
            if not reply["loading"]:
                return seen([{"do": "wait", "ms": 1000}], None, f"{app} is up, hidden, pid {process.pid}.")
            if "didn't compile" in reply["loading"]:
                raise Trouble(current.report(reply))
        if process.poll() is not None:
            current.stopped = f"It ended as it started, exit code {process.returncode}"
            raise Trouble(f"{current.stopped}\n{current.faults()}{current.tail()}")
        time.sleep(0.25)
    raise Trouble(f"Not ready after {READY_SECONDS} s.\n{current.tail()}")


def attach(pid=None):
    global current
    running = sockets()
    listed = "\n".join(f"{each} {name}" for each, name, _ in running) or "nothing (only Debug builds listen)"
    match = [each for each in running if pid is None or each[0] == pid]
    if len(match) != 1:
        raise Trouble(f"Say which pid. Running:\n{listed}")
    if not (current and current.process and current.pid == match[0][0]):
        if current and current.process and current.process.poll() is None:
            raise Trouble(f"The exe launched here (pid {current.pid}) is still running: close it first.")
        current = App(match[0][0], match[0][2])
    return seen([], None, f"Using {match[0][1]}, pid {match[0][0]}. It may be the user's own window: they see all that is done in it.")


def used():
    if not current:
        raise Trouble("No exe is in use: launch one, or attach to a running one.")
    return current


def seen(steps, part, before="", picture=True):
    app = used()
    waits = sum(step.get("ms", 0) for step in steps) / 1000
    reply, png = app.ask(steps, picture, part, seconds=ANSWER_SECONDS + waits)
    text = "\n".join(filter(None, [before, app.report(reply), f"Frame {reply['frame']}."]))
    if part:
        text += f" The picture is {part[2]:g}x{part[3]:g} from ({part[0]:g}, {part[1]:g}): add that to a place read off it."
    content = [{"type": "text", "text": text}]
    if png:
        content.append({"type": "image", "mimeType": "image/png", "data": base64.b64encode(png).decode()})
    return content


def close():
    global current
    app = used()
    if not app.process:
        current = None
        return [{"type": "text", "text": f"Let go of pid {app.pid}. It was running before, so it still is."}]
    how = "closed"
    if app.process.poll() is None:
        try:
            app.ask(quit=True, seconds=10)
            app.process.wait(10)
        except (Trouble, subprocess.TimeoutExpired):
            app.process.kill()
            app.process.wait()
            how = "didn't close, so it was killed"
    current = None
    return [{"type": "text", "text": f"pid {app.pid} {how}. {app.faults()}"}]


PLACE = {"type": "array", "items": {"type": "number"}, "minItems": 2, "maxItems": 2}
PART = {"type": "array", "items": {"type": "number"}, "minItems": 4, "maxItems": 4,
        "description": "[x, y, width, height]: only this part of the frame, pixel for pixel, for a close look."}
STEP = {
    "type": "object", "required": ["do"], "additionalProperties": False,
    "properties": {
        "do": {"enum": ["move", "click", "press", "release", "drag", "wheel", "key", "text", "wait"]},
        "at": {**PLACE, "description": "Where, in the 1920x1080 frame a full picture shows. Without it the pointer stays where it is."},
        "to": {**PLACE, "description": "drag: where it ends."},
        "button": {"enum": ["left", "right", "middle"]},
        "count": {"type": "integer", "description": "click, key: how many times in a row (2 is a double click)."},
        "notches": {"type": "integer", "description": "wheel: how far; up is positive."},
        "key": {"type": "string", "description": "key: SDL's name with what is held, e.g. Ctrl+Shift+Z, F5, Return, Escape, Ctrl+0."},
        "hold": {"type": "string", "description": "click, drag, wheel: keys held meanwhile, e.g. Ctrl or Shift+Alt."},
        "text": {"type": "string", "description": "text: typed a letter at a time into whatever has the keyboard."},
        "ms": {"type": "integer", "description": "wait: how long."},
    },
}
TOOLS = {
    "launch": (launch, "Builds one of Xanadu's exes and starts it hidden, with its own data folder and its own build, then shows its first "
               "usable frame. It keeps running for act and look until close; one at a time.",
               {"app": {"enum": list(APPS)}, "args": {"type": "array", "items": {"type": "string"}, "description": "The exe's own arguments, e.g. --open=render/new_screen."},
                "private": {"type": "boolean", "description": "False to use the user's own data folder (settings, songs). Default true."}}, []),
    "attach": (attach, "Uses an exe that is already running, such as the window the user has open. Ask them before acting in it.",
               {"pid": {"type": "integer", "description": "Which, when more than one runs."}}, []),
    "act": (lambda steps, part=None, picture=True: seen(steps, part, picture=picture),
            "Does steps in turn with the real mouse and keyboard path (SDL events), waits for them to take effect, and returns a picture, what the "
            "console said and any GPU fault. After a lost device it refuses until the next launch.",
            {"steps": {"type": "array", "items": STEP}, "part": PART, "picture": {"type": "boolean", "description": "False for no picture."}}, ["steps"]),
    "look": (lambda part=None: seen([], part), "A picture of the exe now, touching nothing.", {"part": PART}, []),
    "close": (close, "Closes the exe this server launched; one that was attached to is only let go of.", {}, []),
}


def call(name, arguments):
    if name not in TOOLS:
        return {"isError": True, "content": [{"type": "text", "text": f"No tool is called {name}"}]}
    try:
        return {"content": TOOLS[name][0](**arguments)}
    except Trouble as trouble:
        return {"isError": True, "content": [{"type": "text", "text": str(trouble)}]}
    except Exception as error:  # a tool's failure is an answer; the server goes on
        return {"isError": True, "content": [{"type": "text", "text": f"{type(error).__name__}: {error}"}]}


def answer(method, params):
    if method == "initialize":
        return {"protocolVersion": params.get("protocolVersion", "2025-06-18"), "capabilities": {"tools": {}}, "serverInfo": {"name": "xanadu-ui", "version": "1"}}
    if method == "tools/list":
        return {"tools": [{"name": name, "description": text, "inputSchema": {"type": "object", "properties": properties, "required": required, "additionalProperties": False}}
                          for name, (_, text, properties, required) in TOOLS.items()]}
    if method == "tools/call":
        return call(params["name"], params.get("arguments") or {})
    return {} if method == "ping" else None


def main():
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(0))
    try:
        for line in sys.stdin:
            if not line.strip():
                continue
            message = json.loads(line)
            if "id" not in message or "method" not in message:
                continue  # a notification
            result = answer(message["method"], message.get("params") or {})
            said = {"result": result} if result is not None else {"error": {"code": -32601, "message": f"no method {message['method']}"}}
            print(json.dumps({"jsonrpc": "2.0", "id": message["id"], **said}), flush=True)
    finally:
        if current and current.process and current.process.poll() is None:
            current.process.kill()  # nobody is left to use it


if __name__ == "__main__":
    main()
