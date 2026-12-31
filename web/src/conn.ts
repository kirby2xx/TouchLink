import { useSyncExternalStore } from 'react';

// ---------------------------------------------------------------- types shared with the PC
export type AppInfo = { id: string; name: string; source: 'steam' | 'epic' | 'app' | 'custom'; shield: string | null };
export type Level = { vol: number; mute: boolean } | null;
export type AudioState = { master: Level; mic: Level; apps: { id: string; name: string; vol: number; mute: boolean; active: boolean }[] };
type N = number | null | undefined;
export type Stats = { cpu: { name: string; load: N; clock: N; temp: N; tempSource: string | null; threads: number }; gpu: { name?: string; load: N; temp: N; hot: N; memTemp: N; clock: N; power: N; fan: N; vram: N; vramTotal: N; source?: string | null }; ram: { used: number; total: number }; zone: N };
export type Monitor = { id: string; name: string; primary: boolean; x: number; y: number; w: number; h: number; ddc: boolean; brightness?: { cur: number; max: number } | null; contrast?: { cur: number; max: number } | null; input?: number | null };
export type Phase = 'connecting' | 'ready' | 'offline' | 'unpaired' | 'pairing';

export type State = {
  phase: Phase; admin: boolean; pc: string; error: string; device: { id: string; name: string; perms: string[] } | null;
  layout: any; rev: number; guard: string | null; stats: Stats | null; audio: AudioState | null; adminState: any; toast: { id: number; text: string; bad: boolean } | null;
};
let state: State = { phase: 'connecting', admin: false, pc: '', error: '', device: null, layout: null, rev: 0, guard: null, stats: null, audio: null, adminState: null, toast: null };
const subs = new Set<() => void>();
export const get = () => state;
export function set(p: Partial<State>) { state = { ...state, ...p }; subs.forEach(f => f()); }
export function useStore<T>(sel: (s: State) => T): T { return useSyncExternalStore(f => { subs.add(f); return () => subs.delete(f); }, () => sel(state)); }
let toastTimer = 0;
export function toast(text: string, bad = false) { set({ toast: { id: Date.now(), text, bad } }); clearTimeout(toastTimer); toastTimer = window.setTimeout(() => set({ toast: null }), bad ? 4200 : 2200); }

// ---------------------------------------------------------------- device identity: a private key that can't leave this phone
type Ident = { id: string | null; server: string; keys: CryptoKeyPair };
function db(): Promise<IDBDatabase> { return new Promise((r, j) => { const q = indexedDB.open('touchlink', 1); q.onupgradeneeded = () => q.result.createObjectStore('kv'); q.onsuccess = () => r(q.result); q.onerror = () => j(q.error); }); }
async function kv<T>(mode: IDBTransactionMode, f: (s: IDBObjectStore) => IDBRequest): Promise<T> { const d = await db(); try { return await new Promise((r, j) => { const q = f(d.transaction('kv', mode).objectStore('kv')); q.onsuccess = () => r(q.result as T); q.onerror = () => j(q.error); }); } finally { d.close(); } }
const loadIdent = () => kv<Ident | undefined>('readonly', s => s.get('ident'));
const saveIdent = (i: Ident) => kv('readwrite', s => s.put(i, 'ident'));
const clearIdent = () => kv('readwrite', s => s.delete('ident'));
const b64 = (b: ArrayBuffer) => btoa(String.fromCharCode(...new Uint8Array(b)));
const sign = async (k: CryptoKey, t: string) => b64(await crypto.subtle.sign({ name: 'ECDSA', hash: 'SHA-256' }, k, new TextEncoder().encode(t)));

// ---------------------------------------------------------------- socket
let ws: WebSocket | null = null, nextId = 1, retry = 0, timer = 0, topics: Record<string, number> = {}, gen = 0;
const pending = new Map<number, { res: (v: any) => void; rej: (e: Error) => void }>();
/** Live view bypasses the store: pictures and pointer moves go straight to the canvas. */
export const live: { frame: ((b: ArrayBuffer) => void) | null; cursor: ((p: [number, number] | null) => void) | null; state: ((why: string | null) => void) | null } = { frame: null, cursor: null, state: null };
export const ack = () => send({ t: 'ack' });
export const isDesktop = location.pathname === '/desktop';
const token = isDesktop ? (() => { const t = new URLSearchParams(location.hash.slice(1)).get('k'); if (t) sessionStorage.setItem('k', t); return t || sessionStorage.getItem('k') || ''; })() : '';
const send = (o: unknown) => { if (ws?.readyState === 1) ws.send(JSON.stringify(o)); };

export function call<T = any>(m: string, p: Record<string, unknown> = {}): Promise<T> {
  return new Promise((res, rej) => {
    if (ws?.readyState !== 1 || state.phase !== 'ready') return rej(new Error("Your PC isn't connected"));
    const id = nextId++; pending.set(id, { res, rej }); send({ t: 'req', id, m, p });
  });
}
/** Fire and report: shows the PC's own explanation if it refuses. */
export const run = (m: string, p: Record<string, unknown> = {}) => call(m, p).then(r => ({ ok: true as const, r }), (e: Error) => { toast(e.message, true); return { ok: false as const, r: null }; });
export const input = (o: Record<string, unknown>) => send({ t: 'in', ...o });
export function subscribe(t: Record<string, number>) { const same = JSON.stringify(t) === JSON.stringify(topics); topics = t; if (!same && state.phase === 'ready') send({ t: 'sub', topics }); }

function drop() { const w = ws; ws = null; if (w) { w.onclose = w.onmessage = null; w.close(); } pending.forEach(p => p.rej(new Error('The connection to your PC dropped'))); pending.clear(); }

async function connect(pair?: { code: string; name: string }) {
  const g = ++gen; clearTimeout(timer); drop();
  let ident = isDesktop ? undefined : await loadIdent();
  if (g !== gen) return;
  if (!isDesktop && !pair && !ident?.id) { set({ phase: 'unpaired' }); return; }
  if (pair) { set({ phase: 'pairing', error: '' }); if (!ident || ident.id) ident = { id: null, server: '', keys: await crypto.subtle.generateKey({ name: 'ECDSA', namedCurve: 'P-256' }, false, ['sign', 'verify']) as CryptoKeyPair }; if (g !== gen) return; }
  else if (state.phase !== 'offline') set({ phase: 'connecting' });
  const w = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/ws`); w.binaryType = 'arraybuffer'; ws = w;
  const slow = window.setTimeout(() => w.close(), 8000);
  w.onclose = () => { clearTimeout(slow); if (ws !== w) return; drop(); if (pair) set({ phase: 'unpaired', error: state.error || "Couldn't reach your PC. Check that TouchLink is running and you're on the same Wi-Fi" }); else { set({ phase: 'offline', stats: null, audio: null }); if (!document.hidden) timer = window.setTimeout(() => connect(), Math.min(8000, 700 * 2 ** retry++)); } };
  w.onmessage = async e => {
    if (typeof e.data !== 'string') { live.frame ? live.frame(e.data) : ack(); return; }
    const m = JSON.parse(e.data);
    switch (m.t) {
      case 'hello': {
        set({ pc: m.name });
        if (isDesktop) return send({ t: 'admin', token });
        if (pair) {
          const code = pair.code.toUpperCase().replace(/[^A-Z0-9]/g, ''); ident!.server = m.server;
          return send({ t: 'pair', code, name: pair.name, pub: b64(await crypto.subtle.exportKey('raw', ident!.keys.publicKey)), sig: await sign(ident!.keys.privateKey, `touchlink|pair|${m.server}|${m.nonce}|${code}`) });
        }
        return send({ t: 'auth', id: ident!.id, sig: await sign(ident!.keys.privateKey, `touchlink|auth|${m.server}|${m.nonce}`) });
      }
      case 'ready': {
        clearTimeout(slow); retry = 0;
        if (pair) { ident!.id = m.device.id; await saveIdent(ident!); pair = undefined; navigator.storage?.persist?.().catch(() => {}); }
        set({ phase: 'ready', admin: m.admin, device: m.device, layout: m.layout, rev: m.rev, guard: m.guard, error: '' });
        return send({ t: 'sub', topics });
      }
      case 'denied':
        if (m.e === 'unpaired') { drop(); gen++; await clearIdent(); set({ phase: 'unpaired', device: null, error: 'This iPhone was removed from your PC. Pair again to reconnect' }); }
        else if (isDesktop) { drop(); gen++; set({ phase: 'offline', error: m.e }); }
        else set({ error: m.e });
        return;
      case 'res': { const p = pending.get(m.id); pending.delete(m.id); if (p) m.ok ? p.res(m.d) : p.rej(new Error(m.e)); return; }
      case 'ev':
        if (m.k === 'cursor') live.cursor?.(m.d); else if (m.k === 'screen') live.state?.(m.d); else if (m.k === 'stats') set({ stats: m.d }); else if (m.k === 'audio') set({ audio: m.d }); else if (m.k === 'guard') set({ guard: m.d });
        else if (m.k === 'admin') set({ adminState: m.d }); else if (m.k === 'blocked') toast(m.d, true); else if (m.k === 'layout') set({ layout: m.d.layout, rev: m.d.rev });
        else if (m.k === 'perms' && state.device) set({ device: { ...state.device, perms: m.d } });
    }
  };
}
export const pairWith = (code: string, name: string) => connect({ code, name });
export const reconnect = () => { retry = 0; connect(); };
export function start() {
  connect();
  // Battery: the socket closes the moment the phone locks or the app is hidden, and reopens on return.
  document.addEventListener('visibilitychange', () => { if (isDesktop || state.phase === 'unpaired' || state.phase === 'pairing') return; if (document.hidden) { gen++; clearTimeout(timer); drop(); set({ phase: 'connecting' }); } else reconnect(); });
  window.addEventListener('online', () => { if (state.phase === 'offline') reconnect(); });
}

// ---------------------------------------------------------------- app list + icons (cached for the session)
let apps: Promise<AppInfo[]> | null = null; const icons = new Map<string, Promise<string | null>>();
export function listApps(refresh = false) { if (refresh || !apps) { if (refresh) icons.clear(); const p = call<AppInfo[]>('apps.list', { refresh }); apps = p; p.catch(() => { if (apps === p) apps = null; }); } return apps; }
export function appIcon(id: string) { let p = icons.get(id); if (!p) { p = call<string | null>('apps.icon', { id }); p.catch(() => icons.delete(id)); icons.set(id, p); } return p; }
