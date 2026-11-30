import ctypes as c
from ctypes import wintypes as w
from contextlib import closing
import hashlib
import json
from pathlib import Path
import sqlite3
import subprocess
import tempfile


class Credential(c.Structure):
    _fields_ = [
        ("Flags", w.DWORD), ("Type", w.DWORD), ("TargetName", w.LPWSTR),
        ("Comment", w.LPWSTR), ("LastWritten", w.FILETIME),
        ("CredentialBlobSize", w.DWORD), ("CredentialBlob", c.c_void_p),
        ("Persist", w.DWORD), ("AttributeCount", w.DWORD), ("Attributes", c.c_void_p),
        ("TargetAlias", w.LPWSTR), ("UserName", w.LPWSTR),
    ]


def checked(ok):
    if not ok:
        raise c.WinError(c.get_last_error())


api = c.WinDLL("advapi32", use_last_error=True)
api.CredWriteW.argtypes = [c.POINTER(Credential), w.DWORD]
api.CredReadW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, c.POINTER(c.c_void_p)]
api.CredDeleteW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD]
api.CredFree.argtypes = [c.c_void_p]
program = Path(__file__).parent / "bin" / "Release" / "net8.0" / "NativeDatabaseSmoke.exe"
with tempfile.TemporaryDirectory(prefix="Skykeep-native-fixture-") as profile:
    entry = "session:" + hashlib.sha256(profile.encode("utf-8")).hexdigest()[:16]
    target = entry + ".io.github.yashwanthkamireddi.Skykeep"
    fake = json.dumps({"dsid": "skykeep-offline-fixture", "session_token": "offline-fixture-sentinel"})
    raw = fake.encode("utf-16le")
    blob = c.create_string_buffer(raw)
    credential = Credential(Type=1, TargetName=target, CredentialBlobSize=len(raw),
                            CredentialBlob=c.addressof(blob), Persist=2, UserName=entry)
    checked(api.CredWriteW(c.byref(credential), 0))
    try:
        subprocess.run([str(program), profile, "database"], check=True, timeout=30)
        databases = list(Path(profile).glob("libraries/*/library.db"))
        assert len(databases) == 1, databases
        with closing(sqlite3.connect(databases[0].as_uri() + "?mode=ro", uri=True)) as db:
            assert db.execute("pragma quick_check").fetchone() == ("ok",)
            version = db.execute("pragma user_version").fetchone()[0]
            assert version > 0
        print(f"PASS native library.db initialized, schema version {version}, quick_check ok", flush=True)
        subprocess.run([str(program), profile, "signout"], check=True, timeout=30)
        pointer = c.c_void_p()
        if api.CredReadW(target, 1, 0, c.byref(pointer)):
            api.CredFree(pointer)
            raise RuntimeError("The native keyring entry survived sign-out.")
        assert c.get_last_error() == 1168
        print("PASS native sign-out removed dummy credential", flush=True)
    finally:
        if not api.CredDeleteW(target, 1, 0) and c.get_last_error() != 1168:
            raise c.WinError(c.get_last_error())
