// ─────────────────────────────────────────────────────────────────────────────
//  NexVoiceClient.js  –  Official Node.js Bot SDK for NexVoice
//
//  Usage:
//    const { NexVoiceClient } = require('./NexVoiceClient');
//    const bot = new NexVoiceClient('MY_TOKEN', 'http://localhost:9988');
//    bot.on('messageCreate', async ctx => {
//        if (ctx.content === '!ping') await ctx.reply('Pong!');
//    });
//    await bot.login();
// ─────────────────────────────────────────────────────────────────────────────
'use strict';

const EventEmitter = require('events');
const WebSocket    = require('ws');
const https        = require('https');
const http         = require('http');
const { URL }      = require('url');

// ── Opcodes ───────────────────────────────────────────────────────────────────
const Op = {
    DISPATCH:         0,
    HEARTBEAT:        1,
    IDENTIFY:         2,
    PRESENCE_UPDATE:  3,
    VOICE_STATE:      4,
    RESUME:           6,
    RECONNECT:        7,
    INVALID_SESSION:  9,
    HELLO:            10,
    HEARTBEAT_ACK:    11,
};

// ── REST client ───────────────────────────────────────────────────────────────
class NexVoiceRest {
    constructor(token, baseUrl) {
        this._token   = token;
        this._baseUrl = baseUrl.replace(/\/$/, '') + '/api/v1';
    }

    _request(method, path, body) {
        return new Promise((resolve, reject) => {
            const u      = new URL(this._baseUrl + path);
            const isHttps= u.protocol === 'https:';
            const payload= body ? JSON.stringify(body) : null;
            const opts   = {
                hostname: u.hostname, port: u.port || (isHttps ? 443 : 80),
                path: u.pathname + u.search, method,
                headers: {
                    'Authorization': `Bot ${this._token}`,
                    'Content-Type':  'application/json',
                    'Accept':        'application/json',
                    ...(payload ? { 'Content-Length': Buffer.byteLength(payload) } : {}),
                },
            };
            const req = (isHttps ? https : http).request(opts, res => {
                let data = '';
                res.on('data', c => data += c);
                res.on('end',  ()=> {
                    try { resolve({ status: res.statusCode, body: data ? JSON.parse(data) : null }); }
                    catch { resolve({ status: res.statusCode, body: data }); }
                });
            });
            req.on('error', reject);
            if (payload) req.write(payload);
            req.end();
        });
    }

    async get(path)          { return (await this._request('GET',    path)).body; }
    async post(path, body)   { return (await this._request('POST',   path, body)).body; }
    async patch(path, body)  { return (await this._request('PATCH',  path, body)).body; }
    async delete(path)       { const r = await this._request('DELETE', path); return r.status < 300; }

    // ── Messages ────────────────────────────────────────────────────────────
    sendMessage(channelId, content, embed = null)     { return this.post(`/channels/${channelId}/messages`, { content, embed }); }
    deleteMessage(channelId, messageId)               { return this.delete(`/channels/${channelId}/messages/${messageId}`); }
    getMessages(channelId, limit = 50)                { return this.get(`/channels/${channelId}/messages?limit=${limit}`); }

    // ── Channels ────────────────────────────────────────────────────────────
    getChannels()                                     { return this.get('/channels'); }
    getChannel(id)                                    { return this.get(`/channels/${id}`); }
    createChannel(data)                               { return this.post('/channels', data); }
    updateChannel(id, data)                           { return this.patch(`/channels/${id}`, data); }
    deleteChannel(id)                                 { return this.delete(`/channels/${id}`); }

    // ── Users ────────────────────────────────────────────────────────────────
    getUsers()                                        { return this.get('/users'); }
    getUser(id)                                       { return this.get(`/users/${id}`); }
    kickUser(id, reason = '')                         { return this.post(`/users/${id}/kick`,  { reason }); }
    banUser(id, reason = '', duration = 0)            { return this.post(`/users/${id}/ban`,   { reason, durationSeconds: duration }); }
    moveUser(id, channelId)                           { return this.post(`/users/${id}/move`,  { channelId }); }
    muteUser(id, muted)                               { return this.patch(`/users/${id}`,      { muted }); }
    setRole(id, role)                                 { return this.patch(`/users/${id}`,      { role }); }

    // ── Server ────────────────────────────────────────────────────────────
    getServerInfo()                                   { return this.get('/servers/@me'); }

    // ── Commands ─────────────────────────────────────────────────────────────
    registerCommand(def)                              { return this.post('/commands', def); }
    deleteCommand(name)                               { return this.delete(`/commands/${name}`); }
}

// ── Message context ────────────────────────────────────────────────────────────
class MessageContext {
    constructor(event, rest) {
        this._rest     = rest;
        this.message   = event.message;
        this.author    = event.message.author;
        this.content   = event.message.content;
        this.channelId = event.message.channelId;
        this.messageId = event.message.id;
    }

    reply(content, embed = null)    { return this._rest.sendMessage(this.channelId, content, embed); }
    replyEmbed(embed)               { return this.reply('', embed); }
    replySuccess(text)              { return this.replyEmbed({ title: '✅ Success', description: text, color: 0x22C55E }); }
    replyError(text)                { return this.replyEmbed({ title: '❌ Error', description: text, color: 0xED444D }); }
    delete()                        { return this._rest.deleteMessage(this.channelId, this.messageId); }
    kickAuthor(reason = '')         { return this._rest.kickUser(this.author.id, reason); }
    banAuthor(reason = '', secs = 0){ return this._rest.banUser(this.author.id, reason, secs); }
    startsWith(prefix)              { return this.content.toLowerCase().startsWith(prefix.toLowerCase()); }
    args(prefix)                    { return this.content.slice(prefix.length).trim().split(/\s+/); }
}

// ── Main client ────────────────────────────────────────────────────────────────
class NexVoiceClient extends EventEmitter {
    constructor(token, serverUrl) {
        super();
        this._token   = token;
        this._url     = serverUrl;
        this.rest     = new NexVoiceRest(token, serverUrl);
        this._ws      = null;
        this._seq     = 0;
        this._session = '';
        this._hbTimer = null;
        this._hbAcked = true;
        this._commands= [];
        this.user     = null;
    }

    // ── Connect ────────────────────────────────────────────────────────────────
    async login() {
        const wsUrl = this._url.replace('http://', 'ws://').replace('https://', 'wss://').replace(/\/$/, '') + '/gateway';
        this._connect(wsUrl);
        return new Promise(res => this.once('ready', res));
    }

    _connect(url) {
        this._ws = new WebSocket(url, { headers: { Authorization: `Bot ${this._token}` } });
        this._ws.on('message', data => this._handle(JSON.parse(data)));
        this._ws.on('close',   ()   => this._onClose());
        this._ws.on('error',   err  => this.emit('error', err));
    }

    _send(op, d) {
        if (this._ws?.readyState === WebSocket.OPEN)
            this._ws.send(JSON.stringify({ op, d }));
    }

    // ── Payload handler ────────────────────────────────────────────────────────
    _handle(msg) {
        if (msg.s) this._seq = msg.s;
        switch (msg.op) {
            case Op.HELLO:
                this._startHeartbeat(msg.d.heartbeatInterval);
                this._identify();
                break;
            case Op.HEARTBEAT_ACK: this._hbAcked = true; break;
            case Op.RECONNECT:     this._reconnect(); break;
            case Op.INVALID_SESSION: this._session = ''; setTimeout(() => this._identify(), 2000); break;
            case Op.DISPATCH:      this._dispatch(msg.t, msg.d); break;
        }
    }

    _identify() {
        const op = this._session ? Op.RESUME : Op.IDENTIFY;
        const d  = this._session
            ? { token: this._token, sessionId: this._session, seq: this._seq }
            : { token: this._token, intents: ['ALL'], properties: { os: process.platform, sdk: 'nexvoice-node/1.0' } };
        this._send(op, d);
    }

    _startHeartbeat(interval) {
        clearInterval(this._hbTimer);
        this._hbTimer = setInterval(() => {
            if (!this._hbAcked) { this._reconnect(); return; }
            this._hbAcked = false;
            this._send(Op.HEARTBEAT, this._seq || null);
        }, interval);
    }

    _reconnect() {
        clearInterval(this._hbTimer);
        if (this._ws) { this._ws.removeAllListeners(); this._ws.terminate(); }
        setTimeout(() => {
            const wsUrl = this._url.replace('http://', 'ws://').replace('https://', 'wss://').replace(/\/$/, '') + '/gateway';
            this._connect(wsUrl);
        }, 2000);
    }

    _onClose() {
        clearInterval(this._hbTimer);
        this.emit('disconnect');
        setTimeout(() => this._reconnect(), 5000);
    }

    // ── Event dispatch ─────────────────────────────────────────────────────────
    _dispatch(event, data) {
        switch (event) {
            case 'READY':
                this.user     = data.botUser;
                this._session = data.sessionId;
                this.emit('ready', data);
                break;
            case 'MESSAGE_CREATE':
                const ctx = new MessageContext(data, this.rest);
                this.emit('messageCreate', ctx);
                break;
            case 'MESSAGE_DELETE':     this.emit('messageDelete',     data); break;
            case 'CHANNEL_CREATE':     this.emit('channelCreate',     data); break;
            case 'CHANNEL_DELETE':     this.emit('channelDelete',     data); break;
            case 'USER_JOIN':          this.emit('userJoin',          data); break;
            case 'USER_LEAVE':         this.emit('userLeave',         data); break;
            case 'VOICE_JOIN':         this.emit('voiceJoin',         data); break;
            case 'VOICE_LEAVE':        this.emit('voiceLeave',        data); break;
            case 'VOICE_MOVE':         this.emit('voiceMove',         data); break;
            case 'ROLE_UPDATE':        this.emit('roleUpdate',        data); break;
            case 'TYPING_START':       this.emit('typingStart',       data); break;
            case 'STREAM_START':       this.emit('streamStart',       data); break;
            case 'INTERACTION_CREATE': this._handleInteraction(data);        break;
            default:                   this.emit('rawEvent', event, data);
        }
    }

    // ── Slash commands ─────────────────────────────────────────────────────────
    command(name, description, options, handler) {
        this._commands.push({ name, description, options: options || [], handler });
        return this;
    }

    async _registerCommands() {
        for (const cmd of this._commands)
            await this.rest.registerCommand({ name: cmd.name, description: cmd.description, options: cmd.options });
    }

    async _handleInteraction(data) {
        const cmd = this._commands.find(c => c.name === data.interaction.commandName);
        const responder = {
            reply:         (content, embed) => this.rest.sendMessage(data.interaction.channelId, content, embed),
            replyEmbed:    (embed)           => this.rest.sendMessage(data.interaction.channelId, '', embed),
            replySuccess:  (text)            => responder.replyEmbed({ title: '✅ Success', description: text, color: 0x22C55E }),
            replyError:    (text)            => responder.replyEmbed({ title: '❌ Error',   description: text, color: 0xED444D }),
        };
        if (cmd) await cmd.handler(data.interaction, responder);
        else await responder.replyError(`Unknown command: /${data.interaction.commandName}`);
    }

    // ── Shortcuts ──────────────────────────────────────────────────────────────
    sendMessage(channelId, content, embed) { return this.rest.sendMessage(channelId, content, embed); }
    kick(userId, reason)                   { return this.rest.kickUser(userId, reason); }
    ban(userId, reason, secs)              { return this.rest.banUser(userId, reason, secs); }
}

module.exports = { NexVoiceClient, NexVoiceRest, MessageContext };
