# pr0gramm viewer for Logitech G19 (320x240) - G19Control Python plugin
#apis: publish_bgra, clear/text/image/video, play_audio - all host-decoded.
# Media is downloaded into a local cache first -> no loading delay on navigation.

from __future__ import annotations

import base64
import hashlib
import io
import json
import os
import re
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import webbrowser

from PIL import Image as PilImage
from PIL import ImageDraw as PilDraw
from PIL import ImageFont as PilFont

from g19_lcd import (
    WIDTH, HEIGHT,
    publish_bgra, status, error, publish_event,
    on_input, listen, on_shutdown,
    pressed_keys, invalidate_render,
    storage_read, storage_write,
    image as lcd_image, video as lcd_video, stop_video,
    play_audio, stop_audio, set_audio_volume,
    LCD_LEFT, LCD_RIGHT,
    LCD_OK, LCD_MENU, LCD_SETTINGS, LCD_BACK,
)

# ---------------------------------------------------------------------------
# Localization: the same en.txt table the host app exports for child processes
# ---------------------------------------------------------------------------

_translations = None  # None = not loaded yet, {} = loaded (or unavailable)
_translation_phrases = []


def _load_translations():
    global _translations, _translation_phrases
    if _translations is not None:
        return _translations
    _translations = {}
    _translation_phrases = []
    language = os.environ.get("G19CONTROL_LANGUAGE", "").strip().lower()
    if not language.startswith("en"):
        return _translations
    appdata = os.environ.get("APPDATA", "")
    if not appdata:
        return _translations
    path = os.path.join(appdata, "G19Control", "Localization", "en.txt")
    try:
        with open(path, "r", encoding="utf-8") as handle:
            lines = handle.read().splitlines()
    except Exception:
        return _translations  # Missing table: German stays the source of truth.

    phrases = []
    for line in lines:
        if not line or line.startswith("#"):
            continue
        phrase = line.startswith("~")
        content = line[1:] if phrase else line
        if "\t" not in content:
            continue
        key, value = content.split("\t", 1)
        key = key.replace("\\\\", "\\").replace('\\"', '"').replace("\\n", "\n").replace("\\u0020", " ")
        value = value.replace("\\\\", "\\").replace('\\"', '"').replace("\\n", "\n").replace("\\u0020", " ")
        if not key:
            continue
        if phrase:
            # Whole-word rules must not rewrite the middle of a longer word.
            pattern = (r"\b" + re.escape(key) + r"\b"
                       if key[0].isalnum() and key[-1].isalnum()
                       else re.escape(key))
            try:
                phrases.append((len(key), re.compile(pattern), value))
            except re.error:
                continue
        else:
            _translations[key] = value
    # Longest phrase first, so longer rules win over short fragments.
    phrases.sort(key=lambda item: -item[0])
    _translation_phrases = [(pattern, value) for _, pattern, value in phrases]
    return _translations


def tr(text):
    """Translate a German source string with the host's en.txt dictionary.

    Exact keys win; optional "~" phrase rules run longest-first. Without English
    language, a missing table or an unknown key, the German source is returned.
    """
    if not text:
        return text
    table = _load_translations()
    if text in table:
        return table[text]
    for pattern, value in _translation_phrases:
        text = pattern.sub(lambda match, value=value: value, text)
    return text

# ---------------------------------------------------------------------------
# Config (persisted in G19Control plugin storage)
# ---------------------------------------------------------------------------

FLAG_SFW = 1
FLAG_NSFW = 2
FLAG_NSFL = 4
FLAG_POL = 8

_plugin_dir = os.path.dirname(os.path.abspath(__file__))
_cache_dir = os.path.join(_plugin_dir, "__pr0gramm_cache")
_config = {"flags": FLAG_SFW, "session": "", "user": "", "browser_ua": "",
           "audio": 0, "volume": 70, "debug": 0}
_lock = threading.Lock()
_media_lock = threading.Lock()
_cache_max_bytes = 150 * 1024 * 1024  # 150 MB upper bound for the local media cache

def _load_config():
    for key, field, cast in (
        ("pr0gramm.flags", "flags", int),
        ("pr0gramm.session", "session", str),
        ("pr0gramm.user", "user", str),
        ("pr0gramm.audio", "audio", int),
        ("pr0gramm.volume", "volume", int),
        ("pr0gramm.debug", "debug", int),
        ("pr0gramm.browser_ua", "browser_ua", str),
    ):
        try:
            value = storage_read(key, None)
            if value is not None:
                _config[field] = cast(value)
        except Exception:
            pass

def _save_config():
    for key, field in (
        ("pr0gramm.flags", "flags"),
        ("pr0gramm.session", "session"),
        ("pr0gramm.user", "user"),
        ("pr0gramm.audio", "audio"),
        ("pr0gramm.volume", "volume"),
        ("pr0gramm.debug", "debug"),
        ("pr0gramm.browser_ua", "browser_ua"),
    ):
        try:
            storage_write(key, _config[field])
        except Exception:
            pass

_load_config()
os.makedirs(_cache_dir, exist_ok=True)

# ---------------------------------------------------------------------------
# State
# ---------------------------------------------------------------------------

_posts = []
_index = 0
_image = None       # decoded PIL image of current post's thumb (BGRA base frame)
_video_id = None
_audio_id = None
_media_epoch = 0  # incremented on every stop so a slow worker cannot revive old media
_error = ""
_loading = True
_last_fetch = 0.0
_fetch_interval = 60.0
_show_info = False
_settings_open = False
_settings_cooldown = 0.0  # block reopening briefly after the window closes
_settings_root = None  # Tk root reference, so shutdown can close the window
_settings_root_holder = {}
_shutting_down = False
_prev_pressed = set()  # edge detection for direct button polling
_last_nav = 0.0  # debounce: one navigation action per key press
_last_reload = 0.0  # debounce for reload requests (settings / LongPress Back)
_ok_press_time = 0.0  # OK: short = open link, long = info layer
_ok_handled = False
_last_info_toggle = 0.0  # one toggle per press, regardless of the input path
_info_event = "pr0gramm.info"
_info_hide_event = "pr0gramm.info.hide"
_reload_requested = threading.Event()  # wakes the periodic worker immediately
_stream_start_bytes = 256 * 1024  # start the video overlay after this much data
# Diagnostics: show exactly what the host reports for keys
_debug_keys = set()
_debug_events = []
_debug_at = 0.0

def _font(size):
    for name in ("consola.ttf", "arial.ttf", "segoeui.ttf"):
        try:
            return PilFont.truetype(
                os.path.join(os.environ.get("WINDIR", "C:\\Windows"), "Fonts", name), size)
        except Exception:
            pass
    return PilFont.load_default()

_font_small = _font(12)
_font_big = _font(18)

# ---------------------------------------------------------------------------
# Network + local cache
# ---------------------------------------------------------------------------

def _open_url(url, timeout=20):
    # Use the exact browser User-Agent when we have one - Cloudflare/API can be
    # sensitive to it, and the browser just proved this UA works with the cookie.
    ua = _config.get("browser_ua") or "Mozilla/5.0 (G19Control-pr0gramm)"
    headers = {"User-Agent": ua, "X-Requested-With": "XMLHttpRequest"}
    if _config.get("session"):
        headers["Cookie"] = _config["session"]
    req = urllib.request.Request(url, headers=headers)
    return urllib.request.urlopen(req, timeout=timeout)

def _fetch(url, timeout=20):
    with _open_url(url, timeout=timeout) as response:
        return response.read()

def _cache_path(url):
    digest = hashlib.sha1(url.encode("utf-8")).hexdigest()[:24]
    ext = os.path.splitext(urllib.parse.urlparse(url).path)[1].lower()
    if ext not in (".jpg", ".jpeg", ".png", ".mp4", ".webm", ".gif"):
        ext = ".bin"
    return os.path.join(_cache_dir, digest + ext)

def _ensure_cached(url):
    # Returns local path, downloading only if not cached yet.
    path = _cache_path(url)
    if os.path.exists(path + ".downloading"):
        return path  # _stream_video() is still filling it - never download twice
    if os.path.exists(path) and os.path.getsize(path) > 0:
        return path
    tmp = path + ".part"
    raw = _fetch(url)
    with open(tmp, "wb") as f:
        f.write(raw)
    os.replace(tmp, path)
    _trim_cache()
    return path

def _trim_cache():
    # Keep the newest files, evict oldest until the cache is under the limit.
    try:
        files = [os.path.join(_cache_dir, f) for f in os.listdir(_cache_dir)
                 if not f.endswith(".part") and not f.endswith(".downloading")]
        files = [(os.path.getmtime(f), f) for f in files]
        total = sum(os.path.getsize(f) for _, f in files)
        for _, f in sorted(files):
            if total <= _cache_max_bytes:
                break
            try:
                size = os.path.getsize(f)
                os.remove(f)
                total -= size
            except Exception:
                pass
    except Exception:
        pass

def _image_url(post):
    path = post.get("thumb") or post.get("image")
    if not path:
        return None
    return path if path.startswith("http") else "https://img.pr0gramm.com/" + path.lstrip("/")

def _video_url(post):
    path = post.get("image") or ""
    low = path.lower()
    if low.endswith((".mp4", ".webm")):
        return path if path.startswith("http") else "https://img.pr0gramm.com/" + path.lstrip("/")
    return None

def _request_captcha():
    # GET /api/user/captcha -> {"token": "...", "captcha": "data:image/png;base64,..."}
    data = json.loads(_fetch("https://pr0gramm.com/api/user/captcha").decode("utf-8"))
    return data.get("token", ""), data.get("captcha", "")

def _cookie_valid(cookie):
    # GET /api/user/name with the cookie -> {"name": "..."} on success.
    if not cookie:
        return False, ""
    req = urllib.request.Request(
        "https://pr0gramm.com/api/user/name",
        headers={"User-Agent": "Mozilla/5.0", "Cookie": cookie})
    try:
        with urllib.request.urlopen(req, timeout=15) as response:
            data = json.loads(response.read().decode("utf-8"))
        return True, data.get("name", "")
    except Exception:
        return False, ""

def _set_cookie(raw):
    # Accept a full "Cookie:" header or just the ppuid value.
    raw = (raw or "").strip()
    if not raw:
        return False, tr("Kein Cookie eingegeben")
    cookie = raw if "=" in raw else "ppuid=" + raw
    ok, name = _cookie_valid(cookie)
    if not ok:
        return False, tr("Cookie ungueltig oder abgelaufen")
    _config["session"] = cookie
    if name:
        _config["user"] = name
    _save_config()
    return True, "Cookie OK: " + (name or tr("angemeldet"))

def _browser_login(progress=None):
    """Open a real Chromium browser, let the user log in, extract the real session cookie.

    The API uses OAuth2 for programmatic auth; the browser session cookie is the
    only practical way for a private plugin. This starts Playwright Chromium,
    navigates to pr0gramm, waits until /api/user/name succeeds in the browser
    context, then reads all cookies and stores them as a Cookie header.
    Returns (ok, message).
    """
    def report(msg):
        if progress:
            try: progress(msg)
            except Exception: pass
    try:
        from playwright.sync_api import sync_playwright
    except Exception as exc:
        return False, tr("Playwright fehlt: ") + str(exc)[:40]

    try:
        with sync_playwright() as p:
            report(tr("Browser wird gestartet ..."))
            browser = p.chromium.launch(headless=False)
            ctx = browser.new_context()
            page = ctx.new_page()

            # Playwright does not expose the Cookie request header (security), so we
            # read the real cookies from the browser context instead. The browser has
            # already validated them via /api/user/name -> 200, so no second check.
            captured = {"ua": None}
            page.goto("https://pr0gramm.com/user/login", wait_until="domcontentloaded", timeout=30000)
            try:
                captured["ua"] = page.evaluate("navigator.userAgent")
            except Exception:
                pass
            report(tr("Bitte im Browser anmelden ..."))

            deadline = time.time() + 180  # 3 minutes for the user to log in
            cookie_header = None
            name = ""
            while time.time() < deadline:
                # Verify login the way the WEB PAGE does: NSFW items.get succeeds.
                # /api/user/name is OAuth2-protected and returns 403 even for a
                # logged-in browser - waiting for it can never succeed.
                try:
                    result = page.evaluate("""async () => {
                      const r = await fetch('/api/items/get?flags=15&show_junk=0',
                        {headers:{'X-Requested-With':'XMLHttpRequest'}});
                      const d = await r.json();
                      return {status: r.status, items: (d.items||[]).length};
                    }""")
                    if result.get("status") == 200 and result.get("items", 0) > 0:
                        # Send ALL cookies exactly as the browser does - especially "me",
                        # which holds id/u/verified/fl and is the real session cookie.
                        parts = [c["name"] + "=" + c["value"] for c in ctx.cookies()]
                        cookie_header = "; ".join(parts)
                        # Derive display name from the "me" cookie (n field)
                        for c in ctx.cookies():
                            if c["name"] == "me":
                                try:
                                    obj = json.loads(urllib.parse.unquote(c["value"]))
                                    name = obj.get("n", "")
                                except Exception:
                                    pass
                        break
                except Exception:
                    pass
                time.sleep(0.5)

            browser.close()
            if not cookie_header:
                return False, tr("Kein Login erkannt (Timeout)")

            # The browser already proved this cookie works (API returned 200).
            # No second urllib validation - that used a different UA and failed.
            _config["browser_ua"] = captured["ua"] or ""
            _config["session"] = cookie_header
            if name:
                _config["user"] = name
            _save_config()
            return True, "Browser-Login OK: " + (name or tr("angemeldet"))
    except Exception as exc:
        return False, "Browser-Login: " + str(exc)[:50]

def _login(name, password, token, captcha):
    # Real API needs name, password, token (captcha id) and captcha (the solution).
    if not token:
        return False, tr("Captcha fehlt - bitte zuerst laden")
    payload = urllib.parse.urlencode({
        "name": name, "password": password,
        "token": token, "captcha": captcha,
    }).encode("utf-8")
    req = urllib.request.Request(
        "https://pr0gramm.com/api/user/login",
        data=payload,
        headers={"User-Agent": "Mozilla/5.0",
                 "Content-Type": "application/x-www-form-urlencoded",
                 "X-Requested-With": "XMLHttpRequest"},
        method="POST")
    class _NoRedirect(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, req, fp, code, msg, headers, newurl):
            return None
    opener = urllib.request.build_opener(_NoRedirect)
    try:
        response = opener.open(req, timeout=15)
        body = response.read().decode("utf-8")
        headers = response.headers
    except urllib.error.HTTPError as exc:
        body = exc.read().decode("utf-8", "replace")
        headers = exc.headers
    except Exception as exc:
        return False, "Login: " + str(exc)[:50]

    try:
        result = json.loads(body)
    except Exception:
        result = {}
    if result.get("success") is not True:
        # API returns e.g. {"error":"invalidCaptcha","success":false,"ban":null}
        err = result.get("error", "")
        ban = result.get("ban")
        if ban:
            return False, tr("Account gesperrt")
        messages = {
            "invalidCaptcha": tr("Captcha falsch - bitte neu laden"),
            "invalidCredentials": tr("Benutzername oder Passwort falsch"),
            "invalidToken": tr("Captcha abgelaufen - bitte neu laden"),
        }
        return False, "Login: " + messages.get(err, err or tr("fehlgeschlagen"))

    #Modern API returns the session id as "identifier" in the JSON body;
    # older versions set a ppuid cookie. Support both.
    identifier = result.get("identifier")
    if identifier:
        _config["session"] = "ppuid=" + str(identifier)
        _config["user"] = name
        _save_config()
        return True, "Login OK: " + name
    match = re.search(r"ppuid=([^;]+)", headers.get("Set-Cookie", "") or "")
    if match:
        _config["session"] = "ppuid=" + match.group(1)
        _config["user"] = name
        _save_config()
        return True, "Login OK: " + name
    return False, tr("Login: keine Session-ID in der Antwort")

# ---------------------------------------------------------------------------
# Media switching (stop old clips/audio, start new; reloads wake the worker)
# ---------------------------------------------------------------------------

def _request_reload(reset_index=False):
    # OK, "Speichern & Schliessen" and LongPress Back all use this path. The
    # worker waits on _reload_requested instead of blindly sleeping 60 seconds,
    # so a changed filter mask takes effect immediately.
    global _index, _error, _loading, _last_fetch, _last_reload
    now = time.time()
    if now - _last_reload < 0.3:
        return
    _last_reload = now
    _stop_media()
    with _lock:
        _posts = []
        _error = ""
        _loading = True
        _last_fetch = 0.0
        if reset_index:
            _index = 0
    _reload_requested.set()

def _release_media_locked():
    # Called with _media_lock held. Clear the ids before calling the host so no
    # second worker can ever stop the same clip or stream twice.
    global _video_id, _audio_id
    video_id, audio_id = _video_id, _audio_id
    _video_id = None
    _audio_id = None
    if video_id is not None:
        try: stop_video(video_id)
        except Exception: pass
    if audio_id is not None:
        try: stop_audio(audio_id)
        except Exception: pass

def _stop_media():
    # Every navigation/fetch bumps the epoch. A _prepare() that started before
    # the bump sees the mismatch below and does not start stale overlays.
    global _media_epoch
    with _media_lock:
        _media_epoch += 1
        _release_media_locked()

def _start_media(local, epoch, with_audio=True):
    global _video_id, _audio_id
    with _media_lock:
        if epoch != _media_epoch:
            return
        _release_media_locked()
        _video_id = lcd_video(local, 0, 0, WIDTH, HEIGHT, loop=True)
        if with_audio and _config.get("audio"):
            _audio_id = play_audio(local, _config.get("volume", 70), loop=True)

def _start_audio(local, epoch):
    # Progressive streams start the picture early; audio follows when complete.
    global _audio_id
    with _media_lock:
        if epoch != _media_epoch:
            return
        if _audio_id is not None:
            try: stop_audio(_audio_id)
            except Exception: pass
            _audio_id = None
        if _config.get("audio"):
            _audio_id = play_audio(local, _config.get("volume", 70), loop=True)

def _stream_video(url, epoch):
    """Download into the final cache path, starting the overlay after the first chunk.

    pr0gramm MP4s are faststart (moov at the beginning) and served with byte
    ranges, so Media Foundation can decode a file that is still growing. The
    host loops at EOF and reopens the reader, picking up the bytes written in
    the meantime. A ``.downloading`` marker keeps _ensure_cached()/_prefetch()
    from starting a second download of the same URL.
    """
    path = _cache_path(url)
    marker = path + ".downloading"
    started = False
    complete = False
    try:
        with open(marker, "w"):
            pass
        with _open_url(url, timeout=30) as response:
            with open(path, "wb") as out:
                while True:
                    chunk = response.read(65536)
                    if not chunk:
                        complete = True
                        break
                    out.write(chunk)
                    out.flush()
                    if not started and out.tell() >= _stream_start_bytes:
                        started = True
                        _start_media(path, epoch, with_audio=False)
                    with _media_lock:
                        if epoch != _media_epoch:
                            break
        if complete:
            if not started:
                _start_media(path, epoch, with_audio=False)
            try: _start_audio(path, epoch)
            except Exception: pass
    except Exception as exc:
        if started:
            _stop_media()
        with _lock:
            _error = "Video: " + str(exc)[:50]
    finally:
        try: os.remove(marker)
        except Exception: pass
        if not complete:
            try: os.remove(path)
            except Exception: pass
    return path if complete else None

def _prepare(index, epoch=None):
    # Runs in a worker thread. Downloads into cache, then starts overlays.
    # Only the newest epoch may publish an image or start media.
    global _image
    with _media_lock:
        if epoch is None:
            epoch = _media_epoch
    with _lock:
        posts = list(_posts)
    if not posts:
        return
    post = posts[index % len(posts)]

    # Start the video FIRST: a growing local file can already be decoded while
    # a broken/slow thumbnail is still loading (or fails entirely). Clear the
    # previous post's base image immediately - otherwise it stays visible
    # around/behind the overlay until the first decoded video frame arrives.
    vurl = _video_url(post)
    if vurl:
        with _lock:
            _image = None
        try:
            local = _cache_path(vurl)
            if os.path.exists(local + ".downloading"):
                pass  # another _prepare() is already streaming this URL
            elif os.path.exists(local) and os.path.getsize(local) > 0:
                _start_media(local, epoch)
            else:
                _stream_video(vurl, epoch)
        except Exception as exc:
            with _lock:
                _error = "Video: " + str(exc)[:50]

    thumb = None
    try:
        url = _image_url(post)
        if url:
            local = _ensure_cached(url)
            thumb = PilImage.open(local).convert("RGB").resize((WIDTH, HEIGHT), PilImage.LANCZOS)
    except Exception:
        pass
    with _media_lock:
        stale = epoch != _media_epoch
    if not stale:
        with _lock:
            _image = thumb

def _prefetch(index):
    # Cache neighbours in BOTH directions so prev and next never wait for network.
    with _lock:
        posts = list(_posts)
    if not posts:
        return
    count = len(posts)
    for offset in (1, 2, 3, -1, -2, -3):
        post = posts[(index + offset) % count]
        for url in (_image_url(post), _video_url(post)):
            if url:
                try:
                    _ensure_cached(url)
                except Exception:
                    pass

def _worker():
    global _posts, _index, _error, _loading, _last_fetch
    while True:
        # Immediate wake-up for OK / settings-save / LongPress Back; otherwise
        # the normal 60 s refresh interval. A request arriving mid-fetch stays
        # set and triggers a second, fresh fetch right after this one.
        _reload_requested.wait(_fetch_interval)
        _reload_requested.clear()
        try:
            url = "https://pr0gramm.com/api/items/get?flags=%d" % _config["flags"]
            data = json.loads(_fetch(url).decode("utf-8"))
            items = data.get("items", []) or []
            with _lock:
                # Keep the current post across periodic refreshes. New posts are
                # prepended by pr0gramm, so find the same id and keep pointing at it.
                current_id = _posts[_index].get("id") if _posts and _index < len(_posts) else None
                new_index = 0
                if current_id is not None:
                    for n, item in enumerate(items):
                        if item.get("id") == current_id:
                            new_index = n
                            break
                _posts = items
                _index = new_index
                _error = ""
                _loading = False
                _last_fetch = time.time()
            if _show_info:
                _publish_info()  # keep the layer current after a refresh
            _stop_media()
            with _media_lock:
                fetch_epoch = _media_epoch
            _prepare(new_index, fetch_epoch)
            _prefetch(new_index)
        except Exception as exc:
            with _lock:
                _error = str(exc)[:60]
                _loading = False
                _last_fetch = time.time()

# ---------------------------------------------------------------------------
# Settings window (Win32 / Tkinter), LCD_SETTINGS
# ---------------------------------------------------------------------------

def _settings_window():
    global _settings_open
    try:
        import tkinter as tk
    except Exception:
        status(tr("Tkinter nicht verfuegbar"))
        _settings_open = False
        return

    root = tk.Tk()
    _settings_root_holder["root"] = root
    root.title(tr("pr0gramm G19 Einstellungen"))
    root.geometry("620x640+100+60")
    root.resizable(False, False)

    main = tk.Frame(root, padx=16, pady=12)
    main.pack(fill="both", expand=True)
    for col in range(4):
        main.columnconfigure(col, weight=0)
    row = 0

    tk.Label(main, text=tr("Filter (NSFW/NSFL/POL brauchen Login):"),
             font=("Arial", 10, "bold")).grid(row=row, column=0, columnspan=4,
                                              sticky="w", pady=(0, 6))
    row += 1
    flag_vars = {}
    for col, (label, bit) in enumerate((("sfw", FLAG_SFW), ("pol", FLAG_POL),
                                        ("nsfw", FLAG_NSFW), ("nsfl", FLAG_NSFL))):
        var = tk.IntVar(value=1 if _config["flags"] & bit else 0)
        tk.Checkbutton(main, text=label, variable=var).grid(row=row, column=col,
                                                            sticky="w", padx=(0, 16))
        flag_vars[bit] = var
    row += 1

    tk.Frame(main, height=10).grid(row=row, column=0, columnspan=4)
    row += 1
    tk.Label(main, text=tr("Ton:"), font=("Arial", 10, "bold")).grid(
        row=row, column=0, columnspan=4, sticky="w", pady=(0, 6))
    row += 1
    audio_var = tk.IntVar(value=_config["audio"])
    tk.Checkbutton(main, text=tr("Video-Ton auf Host abspielen"),
                   variable=audio_var).grid(row=row, column=0, columnspan=4, sticky="w")
    row += 1
    tk.Label(main, text=tr("Lautstaerke")).grid(row=row, column=0, sticky="w", pady=(6, 0))
    vol = tk.Scale(main, from_=0, to=100, orient="horizontal", length=360)
    vol.set(_config["volume"])
    vol.grid(row=row, column=1, columnspan=3, sticky="w")
    row += 1
    debug_var = tk.IntVar(value=_config["debug"])
    tk.Checkbutton(main, text=tr("Debug-Overlay anzeigen (Tasten)"),
                   variable=debug_var).grid(row=row, column=0, columnspan=4, sticky="w")
    row += 1

    tk.Frame(main, height=10).grid(row=row, column=0, columnspan=4)
    row += 1
    tk.Label(main, text="Login:",
             font=("Arial", 10, "bold")).grid(row=row, column=0, columnspan=4, sticky="w", pady=(0, 6))
    row += 1
    tk.Label(main, text=tr("Oeffnet einen echten Browser. Bitte dort ganz normal"),
             font=("Arial", 8), foreground="gray").grid(row=row, column=0, columnspan=4, sticky="w")
    row += 1
    tk.Label(main, text=tr("anmelden - der Session-Cookie wird automatisch uebernommen."),
             font=("Arial", 8), foreground="gray").grid(row=row, column=0, columnspan=4, sticky="w")
    row += 1

    session_label = tk.Label(
        main, text="Session: " + (tr("aktiv") if _config.get("session") else tr("nicht angemeldet")),
        foreground=("green" if _config.get("session") else "red"))
    session_label.grid(row=row, column=0, columnspan=4, sticky="w", pady=6)
    row += 1
    login_status = tk.Label(main, text="", foreground="blue")
    login_status.grid(row=row, column=0, columnspan=4, sticky="w")
    row += 1

    def do_browser_login():
        def progress(msg):
            # Tk is not thread-safe: update from the main loop
            try: root.after(0, lambda m=msg: login_status.configure(text=m, foreground="blue"))
            except Exception: pass
        def worker():
            ok, msg = _browser_login(progress)
            def done():
                login_status.configure(text=msg, foreground=("green" if ok else "red"))
                if ok:
                    session_label.configure(text=tr("Session: aktiv"), foreground="green")
            try: root.after(0, done)
            except Exception: pass
        threading.Thread(target=worker, daemon=True).start()

    tk.Button(main, text=tr("Mit Browser anmelden"), command=do_browser_login,
              width=24).grid(row=row, column=0, columnspan=4, sticky="w", pady=4)
    row += 1

    def apply():
        global _settings_open, _settings_cooldown, _prev_pressed
        flags = 0
        for bit, var in flag_vars.items():
            if var.get():
                flags |= bit
        _config["flags"] = flags or FLAG_SFW
        _config["audio"] = audio_var.get()
        _config["volume"] = int(vol.get())
        _config["debug"] = debug_var.get()
        # Login/Cookie are handled by their own buttons; save only settings here.
        _save_config()
        _request_reload()
        _settings_open = False
        _settings_cooldown = time.time() + 1.5
        _prev_pressed = set()  # clear held keys so no stale edge reopens
        _settings_root_holder["root"] = None
        root.destroy()

    def close():
        global _settings_open, _settings_cooldown, _prev_pressed
        _settings_open = False
        _settings_cooldown = time.time() + 1.5
        _prev_pressed = set()
        _settings_root_holder["root"] = None
        root.destroy()

    button_bar = tk.Frame(main, pady=12)
    button_bar.grid(row=row, column=0, columnspan=4, sticky="we")
    tk.Button(button_bar, text=tr("Speichern & Schliessen"), command=apply,
              width=22).pack(side="left", padx=(0, 8))
    tk.Button(button_bar, text=tr("Abbrechen"), command=close,
              width=14).pack(side="left")

    root.protocol("WM_DELETE_WINDOW", close)
    root.mainloop()

# ---------------------------------------------------------------------------
# Input: LCD keys only
# ---------------------------------------------------------------------------

def _post_url(post):
    post_id = post.get("id") if post else None
    return "https://pr0gramm.com/new/%s" % post_id if post_id else ""

def _info_payload():
    with _lock:
        posts = list(_posts)
        idx = _index
    if not posts or idx >= len(posts):
        return ""
    post = posts[idx]
    author = str(post.get("user", "?"))[:18]
    title = str(post.get("title", "") or ("by " + author))[:26]
    return "by %s  #%s\n%s  %d/%d" % (
        author, post.get("id", "?"), title, idx + 1, len(posts))

def _publish_info(hide=False):
    # A G19Control global text layer is composited ABOVE image and video overlays.
    # layerevents.json maps these events to update/hide of "pr0gramm Info".
    try:
        if hide:
            publish_event(_info_hide_event)
        else:
            payload = _info_payload()
            if payload:
                publish_event(_info_event, payload)
    except Exception:
        pass

def _toggle_info():
    global _show_info, _last_info_toggle
    now = time.time()
    if now - _last_info_toggle < 0.3:
        return
    _last_info_toggle = now
    _show_info = not _show_info
    _publish_info(hide=not _show_info)

def _open_current_link():
    with _lock:
        posts = list(_posts)
        idx = _index
    if not posts or idx >= len(posts):
        return
    url = _post_url(posts[idx])
    if not url:
        return
    try:
        webbrowser.open(url)
        status(tr("Link im Browser geoeffnet"))
    except Exception as exc:
        with _lock:
            _error = "Browser: " + str(exc)[:50]

def _navigate(action):
    # action: -1 (prev), +1 (next), 0 (reload). Debounced so a single physical
    # press triggers exactly one jump regardless of which input path fires.
    global _index, _last_nav
    now = time.time()
    if now - _last_nav < 0.15:
        return
    _last_nav = now

    if action == 0:
        _request_reload()
        return

    with _lock:
        count = len(_posts)
        if count:
            _index = (_index + action) % count
            index = _index
        else:
            return

    _stop_media()
    if _show_info:
        _publish_info()  # keep the layer in sync with the new post
    threading.Thread(target=_prepare, args=(index,), daemon=True).start()
    threading.Thread(target=_prefetch, args=(index,), daemon=True).start()

def _handle_buttons(new_pressed):
    # Called with the set of keys pressed THIS frame (edges from _prev_pressed).
    # Works for both the callback path and direct polling.
    global _settings_open, _prev_pressed, _settings_cooldown, _ok_press_time, _ok_handled

    edges = new_pressed - _prev_pressed  # only newly pressed keys -> one action per press
    _prev_pressed = set(new_pressed)

    if LCD_SETTINGS in edges:
        if not _settings_open and time.time() >= _settings_cooldown:
            _settings_open = True  # _run() opens the window on the main thread

    if LCD_LEFT in edges:
        _navigate(-1)
    elif LCD_RIGHT in edges:
        _navigate(+1)
    elif LCD_OK in edges:
        _ok_press_time = time.time()
        _ok_handled = False

    # Decide on release: short tap opens the post in the browser, a hold of
    # >= 0.5 s toggles the info layer. A long press must never open the browser.
    if _ok_press_time and not _ok_handled and LCD_OK not in new_pressed:
        long_press = time.time() - _ok_press_time >= 0.5
        _ok_press_time = 0.0
        _ok_handled = True
        if long_press:
            _toggle_info()
        else:
            _open_current_link()

def _on_input(data):
    global _show_info, _debug_keys, _debug_events, _debug_at, _index, _settings_open, _settings_cooldown
    global _ok_press_time, _ok_handled
    # Diagnostics: record raw callback data so we can see whether the host delivers keys at all.
    _debug_keys = set(data.get("pressedKeys", []))
    _debug_events = [(e.get("key"), e.get("kind")) for e in data.get("events", [])
                     if isinstance(e, dict)][-3:]
    _debug_at = time.time()

    # Navigation from the callback path too. Short taps can fall between the
    # 100 ms polling ticks; the shared _prev_pressed edge detection guarantees
    # exactly one action per press even when both paths see the same key.
    try:
        _handle_buttons(set(_debug_keys))
    except Exception:
        pass

    events = data.get("events", [])
    # Settings via callback as well (polling alone can miss the key). The _settings_open
    # guard prevents a second window when both paths see the same press.
    callback_settings = (LCD_SETTINGS in _debug_keys
                         or any(isinstance(e, dict) and e.get("key") == LCD_SETTINGS
                                and e.get("kind") == "Press" for e in events))
    if callback_settings and not _settings_open and time.time() >= _settings_cooldown:
        _settings_open = True  # _run() opens the window on the main thread

    # Kept for longpress actions. Ordinary keys are handled by polling in _run().
    longpresses = {e.get("key") for e in events
                   if isinstance(e, dict) and e.get("kind") == "LongPress"}
    if LCD_MENU in longpresses:
        # The requested "menu long press": toggle the global info layer.
        _toggle_info()
    if LCD_OK in longpresses and not _ok_handled:
        # Secondary path: OK held >= 0.5 s also toggles the info layer, and
        # must never open the browser afterwards.
        _ok_press_time = 0.0
        _ok_handled = True
        _toggle_info()
    if LCD_BACK in longpresses:
        # Long press Back = jump to the beginning AND reload with the current filters.
        _request_reload(reset_index=True)

on_input(_on_input)

def _on_shutdown(data=None):
    # Called when the host unloads the plugin (app closed / page unloaded).
    # Close any settings window - it must never outlive the plugin process.
    global _shutting_down, _settings_open
    _shutting_down = True
    _settings_open = False
    _publish_info(hide=True)
    root_ref = _settings_root_holder.get("root")
    if root_ref is not None:
        try:
            root_ref.after(0, root_ref.destroy)
        except Exception:
            try: root_ref.destroy()
            except Exception: pass

on_shutdown(_on_shutdown)

# ---------------------------------------------------------------------------
# Render loop: BGRA base frame; video/audio are host overlays
# ---------------------------------------------------------------------------

def _draw():
    frame = PilImage.new("RGB", (WIDTH, HEIGHT), (0, 0, 0))
    draw = PilDraw.Draw(frame)
    with _lock:
        img = _image.copy() if _image is not None else None
        err = _error
        loading = _loading

    if img is not None:
        frame.paste(img, (0, 0))
        draw = PilDraw.Draw(frame)

    if err:
        draw.rectangle([0, 0, WIDTH - 1, 18], fill=(0, 0, 0))
        draw.text((4, 3), tr("FEHLER: ") + err, font=_font_small, fill=(255, 80, 80))
    elif loading and img is None:
        draw.text((6, 6), tr("Lade pr0gramm ..."), font=_font_small, fill=(120, 220, 120))

    # Info (uploader / id / title) is drawn by a G19Control global text layer,
    # which stays visible above image and video overlays.

    # --- Diagnostics overlay (only when enabled in settings) ---
    if _config.get("debug"):
        draw.rectangle([0, 0, WIDTH - 1, 58], fill=(0, 0, 0))
        poll = ",".join(sorted(_prev_pressed)) or "-"
        cb = ",".join(sorted(_debug_keys)) or "-"
        ev = ",".join("%s:%s" % (k, v) for k, v in _debug_events) or "-"
        draw.text((4, 2), "KEY poll:" + poll, font=_font_small, fill=(120, 255, 120))
        draw.text((4, 18), "KEY cb:" + cb, font=_font_small, fill=(120, 200, 255))
        draw.text((4, 34), "EV:" + ev[:38], font=_font_small, fill=(255, 200, 120))
        age = time.time() - _debug_at
        draw.text((4, 50), "cb-age:%.1fs" % age, font=_font_small,
                  fill=(120, 255, 120) if age < 2 else (255, 80, 80))

    return frame

def _run():
    _reload_requested.set()  # fetch immediately instead of waiting 60 s at startup
    threading.Thread(target=_worker, daemon=True).start()
    status(tr("pr0gramm gestartet"))
    while not _shutting_down:
        # Direct button polling: reliable even when the page just became active
        # and callback batches have not arrived yet.
        try:
            _handle_buttons(set(pressed_keys()))
        except Exception:
            pass
        # Tkinter must run on the main thread - open the settings window here.
        if _settings_open:
            try:
                _settings_window()
            except Exception:
                pass
            # Keep currently held keys as "already pressed" so a still-held
            # settings key does not count as a new edge. Add a short cooldown
            # for late callback batches arriving after the window closed.
            _prev_pressed = set(pressed_keys())
            _settings_cooldown = time.time() + 1.0
        r, g, b, a = _draw().convert("RGBA").split()
        publish_bgra(PilImage.merge("RGBA", (b, g, r, a)).tobytes())
        time.sleep(0.1)

threading.Thread(target=listen, daemon=True).start()
_run()
