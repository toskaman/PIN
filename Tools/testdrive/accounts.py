"""Test accounts and characters for multi-client QA (local open/strict test servers only).

Signs ClientApi requests exactly like the prod-1962 client (see WebHost.ClientApi/Services/Red5Signature.cs) so a
second client can get its own account and character. Values here are test values, never real credentials.
"""
from __future__ import annotations

import base64
import hashlib
import hmac
import json
import secrets
import time
import urllib.error
import urllib.parse
import urllib.request
from typing import Any

UID_SALT = "-red5salt-2239nknn234j290j09rjdj28fh8fnj234k"
KEY_SALT = "-red5salt-7nc9bsj4j734ughb8r8dhb8938h8by987c4f7h47b"
DEFAULT_API = "http://127.0.0.1:4402"


def uid(email: str) -> str:
    return base64.b64encode(hashlib.sha1((email.strip().lower() + UID_SALT).encode()).digest()).decode()


def key(email: str, password: str) -> str:
    digest = hashlib.sha1((email.strip().lower() + "-" + password + KEY_SALT).encode()).digest()
    for _ in range(199):
        digest = hashlib.sha1(digest).digest()
    return digest.hex()


def signature(email: str, password: str, host: str, path: str, body: bytes, character: int = 0) -> str:
    q = urllib.parse.quote
    params = (f"ver=2&tc={int(time.time())}&nonce={secrets.token_hex(8)}&uid={q(uid(email), safe='')}"
              f"&host={q(host, safe='')}&path={q(path, safe='')}&hbody={hashlib.sha1(body).hexdigest()}&cid={character}")
    sig = hmac.new(key(email, password).encode("ascii"), params.encode("ascii"), hashlib.sha1).hexdigest()
    return f"Red5 {sig} {params} "


def _request(method: str, path: str, body: Any = None, email: str | None = None, password: str | None = None,
             api: str = DEFAULT_API) -> tuple[int, Any]:
    data = b"" if body is None else json.dumps(body).encode()
    req = urllib.request.Request(api + path, data=data if body is not None else None, method=method)
    if body is not None:
        req.add_header("Content-Type", "application/json")
    if email:
        req.add_header("X-Red5-Signature", signature(email, password or "", urllib.parse.urlparse(api).netloc, path, data))
    try:
        with urllib.request.urlopen(req, timeout=15) as resp:
            raw = resp.read()
            status = resp.status
    except urllib.error.HTTPError as err:
        raw, status = err.read(), err.code
    try:
        return status, json.loads(raw) if raw else None
    except ValueError:
        return status, raw.decode("utf-8", "replace")


def ensure_account(email: str, password: str, api: str = DEFAULT_API) -> str:
    """Creates the account if missing; returns 'created' or 'exists'."""
    status, body = _request("POST", "/api/v2/accounts", {"email": email, "confirm_email": email, "password": password,
                                                         "confirm_password": password}, api=api)
    if status == 200:
        return "created"
    if isinstance(body, dict) and body.get("code") == "ERR_ACCOUNT_EXISTS":
        return "exists"
    raise RuntimeError(f"account creation failed: HTTP {status} {body}")


def characters(email: str, password: str, api: str = DEFAULT_API) -> list[dict[str, Any]]:
    status, body = _request("GET", "/api/v2/characters/list", None, email, password, api)
    if status != 200 or not isinstance(body, dict):
        raise RuntimeError(f"character list failed: HTTP {status} {body}")
    return body.get("characters") or []


def ensure_character(email: str, password: str, name: str, frame: int = 76331, gender: str = "male",
                     api: str = DEFAULT_API) -> dict[str, Any]:
    """The account's character called ``name``, created (owned by that account) when missing."""
    ensure_account(email, password, api)
    for char in characters(email, password, api):
        if char.get("name") == name:
            return {"guid": str(char.get("character_guid")), "name": name, "created": False}
    status, body = _request("POST", "/api/v1/characters", {"name": name, "start_class_id": frame,
                                                           "StartClassId": frame, "gender": gender,
                                                           "environment": "prod"}, email, password, api)
    if status != 200 or not isinstance(body, dict):
        raise RuntimeError(f"character creation failed: HTTP {status} {body}")
    return {"guid": str(body.get("character_guid")), "name": name, "created": True}
