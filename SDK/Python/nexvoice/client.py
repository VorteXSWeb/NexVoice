# ─────────────────────────────────────────────────────────────────────────────
#  client.py  –  NexVoice Python Bot SDK
#
#  Usage:
#      import asyncio
#      from nexvoice import NexVoiceClient
#
#      bot = NexVoiceClient("MY_TOKEN", "http://localhost:9988")
#
#      @bot.event
#      async def on_message(ctx):
#          if ctx.content == "!ping":
#              await ctx.reply("Pong! 🏓")
#
#      asyncio.run(bot.start())
# ─────────────────────────────────────────────────────────────────────────────
from __future__ import annotations

import asyncio
import json
import logging
from dataclasses import dataclass, field
from typing import Any, Callable, Coroutine, Optional

import aiohttp

log = logging.getLogger("nexvoice")

# ── Models ────────────────────────────────────────────────────────────────────
@dataclass
class NexUser:
    id:         int    = 0
    nickname:   str    = ""
    role:       str    = "member"
    status:     str    = "online"
    channel_id: int    = 0
    is_muted:   bool   = False
    is_deafened:bool   = False

    @property
    def is_admin(self): return self.role in ("admin", "owner")

    @classmethod
    def from_dict(cls, d: dict) -> "NexUser":
        return cls(
            id=d.get("id", 0), nickname=d.get("nickname", ""),
            role=d.get("role", "member"), status=d.get("status", "online"),
            channel_id=d.get("channelId", 0),
            is_muted=d.get("isMuted", False), is_deafened=d.get("isDeafened", False),
        )

@dataclass
class NexChannel:
    id:          int   = 0
    name:        str   = ""
    description: str   = ""
    type:        str   = "voice"
    parent_id:   int   = 0
    max_users:   int   = 0
    user_count:  int   = 0

    @classmethod
    def from_dict(cls, d: dict) -> "NexChannel":
        return cls(id=d.get("id",0), name=d.get("name",""),
                   description=d.get("description",""), type=d.get("type","voice"),
                   parent_id=d.get("parentId",0), max_users=d.get("maxUsers",0),
                   user_count=d.get("userCount",0))

@dataclass
class NexMessage:
    id:         int        = 0
    channel_id: int        = 0
    content:    str        = ""
    author:     NexUser    = field(default_factory=NexUser)
    timestamp:  str        = ""

    @classmethod
    def from_dict(cls, d: dict) -> "NexMessage":
        return cls(id=d.get("id",0), channel_id=d.get("channelId",0),
                   content=d.get("content",""),
                   author=NexUser.from_dict(d.get("author",{})),
                   timestamp=d.get("timestamp",""))

# ── Message context ────────────────────────────────────────────────────────────
class MessageContext:
    def __init__(self, message: NexMessage, rest: "NexVoiceRest"):
        self._rest = rest
        self.message    = message
        self.author     = message.author
        self.content    = message.content
        self.channel_id = message.channel_id
        self.message_id = message.id

    async def reply(self, content: str, embed: dict | None = None):
        return await self._rest.send_message(self.channel_id, content, embed)

    async def reply_embed(self, embed: dict):
        return await self.reply("", embed)

    async def reply_success(self, text: str):
        return await self.reply_embed({"title": "✅ Success", "description": text, "color": 0x22C55E})

    async def reply_error(self, text: str):
        return await self.reply_embed({"title": "❌ Error", "description": text, "color": 0xED444D})

    async def delete(self):
        return await self._rest.delete_message(self.channel_id, self.message_id)

    async def kick_author(self, reason: str = ""):
        return await self._rest.kick_user(self.author.id, reason)

    async def ban_author(self, reason: str = "", duration: int = 0):
        return await self._rest.ban_user(self.author.id, reason, duration)

    def starts_with(self, prefix: str) -> bool:
        return self.content.lower().startswith(prefix.lower())

    def args(self, prefix: str) -> list[str]:
        return self.content[len(prefix):].strip().split()

# ── REST client ───────────────────────────────────────────────────────────────
class NexVoiceRest:
    def __init__(self, token: str, base_url: str):
        self._token    = token
        self._base_url = base_url.rstrip("/") + "/api/v1"
        self._session: Optional[aiohttp.ClientSession] = None

    async def _session_get(self) -> aiohttp.ClientSession:
        if self._session is None or self._session.closed:
            self._session = aiohttp.ClientSession(
                headers={"Authorization": f"Bot {self._token}", "Accept": "application/json"})
        return self._session

    async def _get(self, path: str) -> Any:
        s = await self._session_get()
        async with s.get(self._base_url + path) as r:
            return await r.json() if r.status < 300 else None

    async def _post(self, path: str, body: dict) -> Any:
        s = await self._session_get()
        async with s.post(self._base_url + path, json=body) as r:
            return await r.json() if r.status < 300 else None

    async def _patch(self, path: str, body: dict) -> bool:
        s = await self._session_get()
        async with s.patch(self._base_url + path, json=body) as r:
            return r.status < 300

    async def _delete(self, path: str) -> bool:
        s = await self._session_get()
        async with s.delete(self._base_url + path) as r:
            return r.status < 300

    # ── Messages ───────────────────────────────────────────────────────────
    async def send_message(self, channel_id: int, content: str, embed: dict | None = None):
        return await self._post(f"/channels/{channel_id}/messages", {"content": content, "embed": embed})

    async def delete_message(self, channel_id: int, message_id: int) -> bool:
        return await self._delete(f"/channels/{channel_id}/messages/{message_id}")

    async def get_messages(self, channel_id: int, limit: int = 50) -> list:
        return await self._get(f"/channels/{channel_id}/messages?limit={limit}") or []

    # ── Users ──────────────────────────────────────────────────────────────
    async def get_users(self) -> list[NexUser]:
        data = await self._get("/users") or []
        return [NexUser.from_dict(u) for u in data]

    async def kick_user(self, user_id: int, reason: str = "") -> bool:
        return bool(await self._post(f"/users/{user_id}/kick", {"reason": reason}))

    async def ban_user(self, user_id: int, reason: str = "", duration: int = 0) -> bool:
        return bool(await self._post(f"/users/{user_id}/ban", {"reason": reason, "durationSeconds": duration}))

    async def move_user(self, user_id: int, channel_id: int) -> bool:
        return bool(await self._post(f"/users/{user_id}/move", {"channelId": channel_id}))

    async def set_role(self, user_id: int, role: str) -> bool:
        return await self._patch(f"/users/{user_id}", {"role": role})

    # ── Server ────────────────────────────────────────────────────────────
    async def get_server_info(self) -> dict | None:
        return await self._get("/servers/@me")

    async def close(self):
        if self._session and not self._session.closed:
            await self._session.close()

# ── Gateway ───────────────────────────────────────────────────────────────────
class _Gateway:
    _OP_HELLO         = 10
    _OP_HEARTBEAT     = 1
    _OP_HEARTBEAT_ACK = 11
    _OP_IDENTIFY      = 2
    _OP_RESUME        = 6
    _OP_DISPATCH      = 0
    _OP_RECONNECT     = 7
    _OP_INVALID       = 9

    def __init__(self, token, url, dispatch_cb):
        self._token      = token
        self._url        = url.replace("http://","ws://").replace("https://","wss://").rstrip("/") + "/gateway"
        self._dispatch   = dispatch_cb
        self._seq        = 0
        self._session    = ""
        self._hb_interval= 30
        self._hb_acked   = True
        self._ws         = None
        self._hb_task    = None

    async def connect(self):
        backoff = 1
        while True:
            try:
                async with aiohttp.ClientSession() as s:
                    async with s.ws_connect(
                        self._url,
                        headers={"Authorization": f"Bot {self._token}"}
                    ) as ws:
                        self._ws = ws
                        backoff  = 1
                        async for msg in ws:
                            if msg.type == aiohttp.WSMsgType.TEXT:
                                await self._handle(json.loads(msg.data))
                            elif msg.type in (aiohttp.WSMsgType.CLOSE, aiohttp.WSMsgType.ERROR):
                                break
            except Exception as e:
                log.warning(f"Gateway disconnected: {e}. Reconnecting in {backoff}s...")
            await asyncio.sleep(backoff)
            backoff = min(backoff * 2, 60)

    async def _handle(self, msg: dict):
        op = msg.get("op")
        d  = msg.get("d")
        if msg.get("s"): self._seq = msg["s"]

        if op == self._OP_HELLO:
            self._hb_interval = d.get("heartbeatInterval", 30000) / 1000
            if self._hb_task: self._hb_task.cancel()
            self._hb_task = asyncio.create_task(self._heartbeat())
            await self._identify()
        elif op == self._OP_HEARTBEAT_ACK:
            self._hb_acked = True
        elif op == self._OP_RECONNECT:
            await self._ws.close()
        elif op == self._OP_INVALID:
            self._session = ""
            await asyncio.sleep(2)
            await self._identify()
        elif op == self._OP_DISPATCH:
            await self._dispatch(msg.get("t", ""), d or {})

    async def _identify(self):
        if self._session:
            await self._send(self._OP_RESUME, {"token": self._token, "sessionId": self._session, "seq": self._seq})
        else:
            await self._send(self._OP_IDENTIFY, {"token": self._token, "intents": ["ALL"]})

    async def _heartbeat(self):
        while True:
            await asyncio.sleep(self._hb_interval)
            if not self._hb_acked:
                await self._ws.close()
                return
            self._hb_acked = False
            await self._send(self._OP_HEARTBEAT, self._seq or None)

    async def _send(self, op, d):
        if self._ws and not self._ws.closed:
            await self._ws.send_json({"op": op, "d": d})

# ── Main client ────────────────────────────────────────────────────────────────
class NexVoiceClient:
    def __init__(self, token: str, server_url: str):
        self._token    = token
        self._url      = server_url
        self.rest      = NexVoiceRest(token, server_url)
        self._handlers: dict[str, list[Callable]] = {}
        self._commands: list[dict] = []
        self._gw       = _Gateway(token, server_url, self._dispatch)
        self.user: Optional[NexUser] = None

    # ── Event decorator ────────────────────────────────────────────────────
    def event(self, coro: Callable) -> Callable:
        name = coro.__name__  # e.g. on_message, on_user_join
        self._handlers.setdefault(name, []).append(coro)
        return coro

    def on(self, event: str, coro: Callable):
        self._handlers.setdefault(f"on_{event}", []).append(coro)

    # ── Command decorator ──────────────────────────────────────────────────
    def command(self, name: str, description: str = "", options: list | None = None):
        def decorator(coro: Callable):
            self._commands.append({"name": name, "description": description,
                                   "options": options or [], "handler": coro})
            return coro
        return decorator

    # ── Event dispatch ─────────────────────────────────────────────────────
    async def _dispatch(self, event: str, data: dict):
        mapping = {
            "READY":              "on_ready",
            "MESSAGE_CREATE":     "on_message",
            "MESSAGE_DELETE":     "on_message_delete",
            "CHANNEL_CREATE":     "on_channel_create",
            "CHANNEL_DELETE":     "on_channel_delete",
            "USER_JOIN":          "on_user_join",
            "USER_LEAVE":         "on_user_leave",
            "VOICE_JOIN":         "on_voice_join",
            "VOICE_LEAVE":        "on_voice_leave",
            "ROLE_UPDATE":        "on_role_update",
            "TYPING_START":       "on_typing_start",
            "STREAM_START":       "on_stream_start",
            "INTERACTION_CREATE": "on_interaction",
        }
        handler_name = mapping.get(event, f"on_{event.lower()}")

        if event == "READY":
            self.user = NexUser.from_dict(data.get("botUser", {}))
            data["_client"] = self
        elif event == "MESSAGE_CREATE":
            msg = NexMessage.from_dict(data.get("message", {}))
            data = MessageContext(msg, self.rest)
        elif event in ("USER_JOIN", "USER_LEAVE"):
            data = NexUser.from_dict(data.get("user", {}))

        for handler in self._handlers.get(handler_name, []):
            try:
                result = handler(data)
                if asyncio.iscoroutine(result):
                    await result
            except Exception as e:
                log.error(f"Error in {handler_name}: {e}")

    async def _register_commands(self):
        for cmd in self._commands:
            await self.rest._post("/commands", {
                "name": cmd["name"], "description": cmd["description"], "options": cmd["options"]
            })

    # ── Start ──────────────────────────────────────────────────────────────
    async def start(self):
        await self._register_commands()
        await self._gw.connect()

    async def close(self):
        await self.rest.close()

    # ── Shortcuts ──────────────────────────────────────────────────────────
    async def send_message(self, channel_id: int, content: str, embed: dict | None = None):
        return await self.rest.send_message(channel_id, content, embed)
