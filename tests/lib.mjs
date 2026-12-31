import WebSocket from 'ws'; import crypto from 'node:crypto'; import fs from 'node:fs';
export const TLS = process.env.TL_TLS === '1', HOST = process.env.TL_HOST || 'vm.local', CA = process.env.TL_CA ? fs.readFileSync(process.env.TL_CA) : undefined;
const lookup = (h, o, cb) => o.all ? cb(null, [{ address: '127.0.0.1', family: 4 }]) : cb(null, '127.0.0.1', 4);
export class Client {
  constructor(ws) { this.ws = ws; this.q = []; this.w = []; this.n = 0; this.pend = {}; this.ev = {}; this.closed = new Promise(r => ws.on('close', r));
    this.frames = []; ws.on('message', (d, bin) => { if (bin) { this.frames.push({ at: Date.now(), crop: [0, 2, 4, 6].map(i => d.readUInt16LE(i) / 65535), jpg: Buffer.from(d.subarray(8)) }); if (!this.noAck) this.send({ t: 'ack' }); return; } const m = JSON.parse(d); if (m.t === 'res') { const p = this.pend[m.id]; delete this.pend[m.id]; m.ok ? p.res(m.d) : p.rej(new Error(m.e)); } else if (m.t === 'ev') { this.ev[m.k] = m.d; (this.evs ??= []).push(m); } else { const f = this.w.shift(); f ? f(m) : this.q.push(m); } }); ws.on('error', () => {}); }
  next() { return this.q.length ? Promise.resolve(this.q.shift()) : Promise.race([new Promise(r => this.w.push(r)), this.closed.then(() => null)]); }
  send(o) { this.ws.send(JSON.stringify(o)); }
  req(m, p = {}) { const id = ++this.n; return new Promise((res, rej) => { this.pend[id] = { res, rej }; this.send({ t: 'req', id, m, p }); }); }
  async event(k, ms = 6000, test = () => true) { const t = Date.now(); while (Date.now() - t < ms) { if (k in this.ev && test(this.ev[k])) return this.ev[k]; await sleep(50); } throw new Error('no event ' + k); }
}
export const sleep = ms => new Promise(r => setTimeout(r, ms));
export async function open(origin) { const u = `${TLS ? 'wss' : 'ws'}://${HOST}:47801/ws`; return conn(u, origin ?? `${TLS ? 'https' : 'http'}://${HOST}:47801`); }
async function conn(u, origin) { const ws = new WebSocket(u, { origin, ca: CA, lookup }); const c = new Client(ws); await new Promise((r, j) => { ws.once('open', r); ws.once('error', j); }); return c; }
export async function admin(token) { const c = await conn('ws://127.0.0.1:47802/ws', 'http://127.0.0.1:47802'); await c.next(); c.send({ t: 'admin', token }); c.hello = await c.next(); return c; }
export function key() { const { publicKey, privateKey } = crypto.generateKeyPairSync('ec', { namedCurve: 'P-256' }); const j = publicKey.export({ format: 'jwk' }); return { pub: Buffer.concat([Buffer.from([4]), Buffer.from(j.x, 'base64url'), Buffer.from(j.y, 'base64url')]).toString('base64'), sign: t => crypto.sign('sha256', Buffer.from(t), { key: privateKey, dsaEncoding: 'ieee-p1363' }).toString('base64') }; }
export async function pair(code, k, name = 'Test iPhone', tamper) { const c = await open(); const h = await c.next(); c.send({ t: 'pair', code, name, pub: k.pub, sig: k.sign(`touchlink|pair|${h.server}|${h.nonce}|${code}` + (tamper || '')) }); c.hello = await c.next(); return c; }
export async function auth(id, k, nonce) { const c = await open(); const h = await c.next(); c.send({ t: 'auth', id, sig: k.sign(`touchlink|auth|${h.server}|${nonce ?? h.nonce}`) }); c.hello = await c.next(); return c; }
let pass = 0, fail = 0; export async function t(name, f) { try { const r = await f(); pass++; console.log('PASS', name, r ? '- ' + r : ''); } catch (e) { fail++; console.log('FAIL', name, '-', e.message); } }
export function eq(a, b, m = '') { if (JSON.stringify(a) !== JSON.stringify(b)) throw new Error(`${m} expected ${JSON.stringify(b)} got ${JSON.stringify(a)}`); }
export function ok(v, m) { if (!v) throw new Error(m || 'not ok'); }
export async function rejects(p, re) { try { await p; } catch (e) { if (!re.test(e.message)) throw new Error('wrong error: ' + e.message); return e.message; } throw new Error('was allowed'); }
export function done() { console.log(`\n${pass} passed, ${fail} failed`); process.exit(fail ? 1 : 0); }
