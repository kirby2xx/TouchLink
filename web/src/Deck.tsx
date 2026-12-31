import { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { AnimatePresence, motion } from 'motion/react';
import { Check, ChevronRight, Plus, Shield, Trash2, X } from 'lucide-react';
import { call, listApps, run, subscribe, toast, useStore, type AppInfo, type Monitor } from './conn';
import { COLORS, METRICS, cap, currentLayout, defaults, guarded, perform, permFor, saveLayout, uid, type Action, type Layout, type Metric, type Size, type Step, type Tile } from './model';
import { AppArt, ICONS, Icon, Sheet, Slider } from './ui';
import { reading } from './Stats';

const SPAN: Record<Size, [number, number]> = { '1x1': [1, 1], '2x1': [2, 1], '2x2': [2, 2], '4x1': [4, 1] };
const remembered = () => { try { return localStorage.getItem('profile') ?? ''; } catch { return ''; } };

export function Deck() {
  const saved = useStore(s => s.layout); const canEdit = useStore(s => s.device?.perms.includes('edit') ?? false); const [draft, setDraft] = useState<Layout | null>(null); const layout = draft ?? currentLayout(saved);
  const [pid, setPid] = useState(remembered); const prof = layout.profiles.find(p => p.id === pid) ?? layout.profiles[0]; const [editing, setEditing] = useState<Tile | null>(null); const [adding, setAdding] = useState(false); const [profSheet, setProfSheet] = useState(false); const [shot, setShot] = useState<{ file: string; preview: string } | null>(null);
  const pick = (id: string) => { setPid(id); try { localStorage.setItem('profile', id); } catch { /* private mode */ } };
  const edit = draft !== null; const kinds = prof.tiles.map(t => t.action.do);
  const want = JSON.stringify({ guard: 2000, ...(kinds.includes('stat') ? { stats: 2000 } : {}), ...(kinds.some(k => k === 'volume' || k === 'mute') ? { audio: 1500 } : {}) });
  useEffect(() => subscribe(JSON.parse(want)), [want]);
  const setTiles = (f: (t: Tile[]) => Tile[]) => setDraft(d => d && { profiles: d.profiles.map(p => p.id === prof.id ? { ...p, tiles: f(p.tiles) } : p) });
  const done = async () => { if (draft && await saveLayout(draft)) { setDraft(null); toast('Layout saved'); } };

  return <div className="page deck">
    <div className="bar"><nav className="pills" aria-label="Profiles">{layout.profiles.map(p => <button key={p.id} className={p.id === prof.id ? 'on' : ''} aria-current={p.id === prof.id} onClick={() => p.id === prof.id && edit ? setProfSheet(true) : pick(p.id)}>{p.id === prof.id && <motion.i layoutId="pill" transition={{ type: 'spring', stiffness: 500, damping: 38 }} />}<span><Icon n={p.icon} s={17} />{p.name}</span></button>)}
      {edit && <button aria-label="Add profile" onClick={() => { const id = uid(); setDraft(d => d && { profiles: [...d.profiles, { id, name: 'New profile', icon: 'Star', tiles: [] }] }); pick(id); setProfSheet(true); }}><span><Plus size={17} /></span></button>}</nav></div>
    <Grid key={prof.id} tiles={prof.tiles} edit={edit} onOrder={setTiles} onOpen={setEditing} run={a => perform(a, { profile: pick, shot: setShot })} />
    {!prof.tiles.length && <p className="empty">{edit ? 'Tap Add button to put your first button here.' : 'This profile is empty. Tap Edit layout to add buttons.'}</p>}
    <div className="editbar">{edit ? <><button className="ghost" onClick={() => setDraft(null)}>Cancel</button><button className="ghost" onClick={() => setAdding(true)}><Plus size={18} /> Add button</button><button className="big" onClick={done}><Check size={18} /> Save</button></> : canEdit && <button className="ghost" onClick={() => setDraft(structuredClone(layout))}>Edit layout</button>}</div>

    <TileEditor key={editing?.id ?? 'none'} tile={editing} layout={layout} onClose={() => setEditing(null)} onSave={t => { setTiles(l => l.map(x => x.id === t.id ? t : x)); setEditing(null); }} onDelete={id => { setTiles(l => l.filter(x => x.id !== id)); setEditing(null); }} />
    <AddSheet open={adding} layout={layout} onClose={() => setAdding(false)} onAdd={t => { setTiles(l => [...l, t]); setAdding(false); if (t.action.do === 'keys' || t.action.do === 'macro') setEditing(t); }} />
    <Sheet open={profSheet && edit} onClose={() => setProfSheet(false)} title="Profile">
      <label className="f">Name<input value={prof.name} maxLength={24} onChange={e => setDraft(d => d && { profiles: d.profiles.map(p => p.id === prof.id ? { ...p, name: e.target.value } : p) })} /></label>
      <IconPicker value={prof.icon} onChange={icon => setDraft(d => d && { profiles: d.profiles.map(p => p.id === prof.id ? { ...p, icon } : p) })} />
      <button className="row" onClick={() => { const c = { ...structuredClone(prof), id: uid(), name: prof.name + ' copy' }; c.tiles.forEach(t => t.id = uid()); setDraft(d => d && { profiles: [...d.profiles, c] }); pick(c.id); }}>Duplicate this profile<ChevronRight size={18} /></button>
      <button className="row" onClick={() => { const def = defaults(); setDraft(d => d && { profiles: [...d.profiles, ...def.profiles.map(p => ({ ...p, id: uid() }))] }); setProfSheet(false); }}>Add the three starter profiles<ChevronRight size={18} /></button>
      {layout.profiles.length > 1 && <button className="row danger" onClick={() => { setDraft(d => d && { profiles: d.profiles.filter(p => p.id !== prof.id) }); setProfSheet(false); }}>Delete profile<Trash2 size={18} /></button>}
    </Sheet>
    <Sheet open={!!shot} onClose={() => setShot(null)} title="Screenshot saved">{shot && <><img className="shot" src={shot.preview} alt="Preview of the screenshot" /><p className="hint">On your PC in Pictures › TouchLink<br />{shot.file}</p></>}</Sheet>
  </div>;
}

/** Tile grid. In edit mode, press and drag a tile to move it; the others flow around it. */
function Grid({ tiles, edit, onOrder, onOpen, run: go }: { tiles: Tile[]; edit: boolean; onOrder: (f: (t: Tile[]) => Tile[]) => void; onOpen: (t: Tile) => void; run: (a: Action) => Promise<{ ok: boolean }> | undefined }) {
  const grid = useRef<HTMLDivElement>(null); const [drag, setDrag] = useState<{ id: string; x: number; y: number; w: number; h: number; dx: number; dy: number } | null>(null);
  const st = useRef({ press: 0, id: '', sx: 0, sy: 0, moved: false, lock: 0, dragging: false, lx: 0, ly: 0, raf: 0 }); const ord = useRef(onOrder); ord.current = onOrder;
  useEffect(() => { const el = grid.current!; const stop = (e: TouchEvent) => { if (st.current.dragging) e.preventDefault(); }; el.addEventListener('touchmove', stop, { passive: false }); return () => { el.removeEventListener('touchmove', stop); clearTimeout(st.current.press); cancelAnimationFrame(st.current.raf); }; }, []);
  const down = (e: React.PointerEvent, t: Tile) => {
    if (!edit) return; const r = e.currentTarget.getBoundingClientRect(), s = st.current; Object.assign(s, { id: t.id, sx: e.clientX, sy: e.clientY, lx: e.clientX, ly: e.clientY, moved: false }); clearTimeout(s.press); const pid = e.pointerId;
    s.press = window.setTimeout(() => { s.dragging = true; try { grid.current!.setPointerCapture(pid); } catch { return void (s.dragging = false); } setDrag({ id: t.id, x: s.lx, y: s.ly, w: r.width, h: r.height, dx: s.sx - r.left, dy: s.sy - r.top }); s.raf = requestAnimationFrame(edge); }, e.pointerType === 'mouse' ? 90 : 170);
  };
  const edge = () => { const s = st.current; if (!s.dragging) return; const sc = grid.current!.closest('.scroll') as HTMLElement | null; if (sc) { if (s.ly < 130) sc.scrollTop -= 7; else if (s.ly > innerHeight - 150) sc.scrollTop += 7; } s.raf = requestAnimationFrame(edge); };
  const move = (e: React.PointerEvent) => {
    const s = st.current; s.lx = e.clientX; s.ly = e.clientY; if (Math.hypot(e.clientX - s.sx, e.clientY - s.sy) > 8) { s.moved = true; if (!s.dragging) clearTimeout(s.press); }
    if (!s.dragging) return; setDrag(d => d && { ...d, x: e.clientX, y: e.clientY }); if (Date.now() < s.lock) return;
    const over = document.elementsFromPoint(e.clientX, e.clientY).map(x => (x as HTMLElement).closest<HTMLElement>('[data-tile]')).find(x => x && x.dataset.tile !== s.id && grid.current!.contains(x)); if (!over) return;
    s.lock = Date.now() + 240; const to = over.dataset.tile!; ord.current(l => { const a = l.findIndex(x => x.id === s.id), b = l.findIndex(x => x.id === to); if (a < 0 || b < 0) return l; const n = [...l]; const [m] = n.splice(a, 1); n.splice(b, 0, m); return n; });
  };
  const up = (cancel = false) => { const s = st.current; clearTimeout(s.press); cancelAnimationFrame(s.raf); s.moved ||= s.dragging || cancel; s.dragging = false; s.id = ''; setDrag(null); };
  const dragged = drag && tiles.find(t => t.id === drag.id);
  return <><div ref={grid} className={`grid ${edit ? 'edit' : ''}`} onPointerMove={edit ? move : undefined} onPointerUp={edit ? () => up() : undefined} onPointerCancel={edit ? () => up(true) : undefined}>
    {tiles.map(t => <motion.div key={t.id} layout={edit ? 'position' : false} data-tile={t.id} transition={{ type: 'spring', stiffness: 480, damping: 40 }} className={`cell ${drag?.id === t.id ? 'gone' : ''}`} style={{ gridColumn: `span ${SPAN[t.size][0]}`, gridRow: `span ${SPAN[t.size][1]}` }} onPointerDown={e => down(e, t)} onClick={() => edit && !st.current.moved && onOpen(t)} onContextMenu={e => edit && e.preventDefault()}><TileView t={t} edit={edit} run={go} /></motion.div>)}
  </div>{drag && dragged && <div className="floating" style={{ width: drag.w, height: drag.h, transform: `translate3d(${drag.x - drag.dx}px,${drag.y - drag.dy}px,0) scale(1.06)` }}><TileView t={dragged} edit run={() => undefined} /></div>}</>;
}

function TileView({ t, edit, run: go }: { t: Tile; edit: boolean; run: (a: Action) => Promise<{ ok: boolean }> | undefined }) {
  const a = t.action, guard = useStore(s => s.guard), allowed = useStore(s => !permFor(a) || (s.device?.perms.includes(permFor(a)) ?? true)); const off = !edit && (!allowed || (!!guard && guarded(a))); const [state, setState] = useState<'' | 'busy' | 'ok'>(''); const tm = useRef(0);
  const style = { '--c': COLORS[t.color] ?? COLORS.violet } as React.CSSProperties;
  const level = useStore(s => a.do === 'volume' || a.do === 'mute' ? (a.target === 'master' || a.target === 'mic' ? s.audio?.[a.target] : s.audio?.apps.find(x => x.id === a.target)) ?? null : null);
  const muted = a.do === 'mute' && level?.mute;
  const press = async () => { if (edit) return; if (off) return toast(!allowed ? "This phone isn't allowed to do that. Change it in TouchLink on the PC" : 'Paused by Game Guard', true); clearTimeout(tm.current); setState('busy'); const r = await go(a); setState(r?.ok ? 'ok' : ''); tm.current = window.setTimeout(() => setState(''), 450); };
  if (a.do === 'volume' || a.do === 'brightness') return <div className={`tile wide ${edit ? 'noact' : ''} ${off ? 'off' : ''}`} style={style}>{a.do === 'volume' ? <Slider label={t.label} value={level?.vol ?? null} disabled={edit || off || !level} vertical={t.size === '2x2'} onChange={v => run('audio.set', { id: a.target, vol: v })}><Icon n={level?.mute ? 'VolumeX' : t.icon} s={20} /><span>{t.label}</span></Slider> : <Brightness t={t} monitor={a.monitor} disabled={edit || off} />}{edit && <EditDot label={t.label} />}</div>;
  if (a.do === 'stat') return <div className={`tile stat s${t.size} ${edit ? 'noact' : ''}`} style={style}><Stat metric={a.metric} label={t.label} />{edit && <EditDot label={t.label} />}</div>;
  return <motion.button className={`tile key s${t.size} ${state} ${off ? 'off' : ''} ${muted ? 'muted' : ''}`} style={style} whileTap={edit ? undefined : { scale: .93 }} transition={{ type: 'spring', stiffness: 700, damping: 28 }} onClick={press} aria-disabled={off} aria-label={edit ? `Edit ${t.label}` : t.label} aria-pressed={a.do === 'mute' ? !!muted : undefined}>
    {a.do === 'launch' && t.icon === 'app' ? <AppArt id={a.app} name={a.name} /> : <Icon n={muted ? (a.do === 'mute' && a.target === 'mic' ? 'Mic' : 'VolumeX') : t.icon} s={t.size === '2x2' ? 44 : 25} />}<span>{muted ? 'Muted' : t.label}</span>{edit && <EditDot label={t.label} />}</motion.button>;
}
const EditDot = ({ label }: { label: string }) => <i className="dot" aria-label={`Edit ${label}`}><Icon n="Pencil" s={11} /></i>;

function Brightness({ t, monitor, disabled }: { t: Tile; monitor: string; disabled: boolean }) {
  const [m, setM] = useState<Monitor | null | undefined>(); const ready = useStore(s => s.phase === 'ready');
  useEffect(() => { if (ready && !disabled) call<{ monitors: Monitor[] }>('display.list').then(r => setM(r.monitors.find(x => monitor ? x.id === monitor : x.primary) ?? null), () => {}); }, [ready, monitor, disabled]);
  const b = m?.brightness; return <Slider label={t.label} value={b ? b.cur / b.max : null} disabled={disabled || !b} onChange={v => { setM(x => x?.brightness ? { ...x, brightness: { ...x.brightness, cur: v * x.brightness.max } } : x); run('display.set', { id: monitor, what: 'brightness', v }); }}><Icon n={t.icon} s={20} /><span>{m === null || (m && !b) ? "This monitor can't be dimmed remotely" : t.label}</span></Slider>;
}
function Stat({ metric, label }: { metric: Metric; label: string }) { const s = useStore(x => x.stats); const r = reading(s, metric); return <><span className="k">{label}</span><strong className={r.v === null ? 'na' : ''}>{r.v === null ? (s ? 'Not available' : '…') : <>{r.text}<small>{r.unit}</small></>}</strong><i className="meter"><b style={{ transform: `scaleX(${r.f})` }} /></i></>; }

// ---------------------------------------------------------------- editors
export function IconPicker({ value, onChange }: { value: string; onChange: (v: string) => void }) { return <fieldset className="f"><legend>Icon</legend><div className="icons">{Object.keys(ICONS).map(n => <button type="button" key={n} aria-label={n} aria-pressed={n === value} className={n === value ? 'on' : ''} onClick={() => onChange(n)}><Icon n={n} s={21} /></button>)}</div></fieldset>; }
const KEYSET = [['ctrl', 'shift', 'alt', 'win'], ['esc', 'tab', 'enter', 'space', 'backspace', 'delete', 'insert', 'printscreen'], ['up', 'down', 'left', 'right', 'home', 'end', 'pageup', 'pagedown'], Array.from({ length: 24 }, (_, i) => 'f' + (i + 1)), [...'abcdefghijklmnopqrstuvwxyz'], [...'1234567890'], ['-', '=', '[', ']', ';', "'", ',', '.', '/', '\\', '`']];
function KeyPicker({ keys, onChange }: { keys: string[]; onChange: (k: string[]) => void }) { return <div className="keyp"><div className="chord" aria-live="polite">{keys.length ? keys.map(k => <kbd key={k}>{cap(k)}</kbd>) : <span>Tap up to 6 keys</span>}</div>{KEYSET.map((g, i) => <div key={i} className="keys">{g.map(k => <button type="button" key={k} className={keys.includes(k) ? 'on' : ''} aria-pressed={keys.includes(k)} onClick={() => onChange(keys.includes(k) ? keys.filter(x => x !== k) : keys.length < 6 ? [...keys, k] : keys)}>{cap(k)}</button>)}</div>)}</div>; }

function MacroEditor({ steps, onChange }: { steps: Step[]; onChange: (s: Step[]) => void }) {
  const [open, setOpen] = useState<number | null>(null); const [pick, setPick] = useState(false); const up = (i: number, s: Step) => onChange(steps.map((x, j) => j === i ? s : x));
  const add = (s: Step) => { onChange([...steps, s]); setOpen(steps.length); }; const name = (s: Step) => s.type === 'keys' ? (s.keys.map(cap).join(' + ') || 'Choose keys') : s.type === 'text' ? `Type “${s.text}”` : s.type === 'wait' ? `Wait ${s.ms / 1000} s` : s.type === 'launch' ? `Open ${s.name}` : s.type === 'media' ? 'Play / Pause' : s.type === 'mute' ? 'Mute or unmute' : 'Click';
  return <fieldset className="f"><legend>Steps</legend><ol className="macro">{steps.map((s, i) => <li key={i}><div><button type="button" onClick={() => setOpen(open === i ? null : i)}><em>{i + 1}</em>{name(s)}</button><button type="button" aria-label="Move up" disabled={!i} onClick={() => { const n = [...steps];[n[i - 1], n[i]] = [n[i], n[i - 1]]; onChange(n); }}>↑</button><button type="button" aria-label="Remove step" onClick={() => { onChange(steps.filter((_, j) => j !== i)); setOpen(null); }}><X size={16} /></button></div>
    {open === i && s.type === 'keys' && <KeyPicker keys={s.keys} onChange={keys => up(i, { type: 'keys', keys })} />}{open === i && s.type === 'text' && <input aria-label="Text to type" value={s.text} maxLength={2000} onChange={e => up(i, { type: 'text', text: e.target.value })} />}{open === i && s.type === 'wait' && <input aria-label="Seconds to wait" type="number" inputMode="decimal" min={0} max={60} step={.1} defaultValue={s.ms / 1000} onChange={e => up(i, { type: 'wait', ms: Math.max(0, Math.min(60, +e.target.value || 0)) * 1000 })} />}</li>)}</ol>
    {steps.length < 50 && <div className="keys">{([['Keys', { type: 'keys', keys: [] }], ['Text', { type: 'text', text: '' }], ['Wait', { type: 'wait', ms: 500 }], ['Play / Pause', { type: 'media', cmd: 'playpause' }], ['Mute', { type: 'mute', app: 'master' }], ['Click', { type: 'click', button: 'left' }]] as [string, Step][]).map(([n, s]) => <button type="button" key={n} onClick={() => add(s)}>+ {n}</button>)}<button type="button" onClick={() => setPick(true)}>+ Open app</button></div>}
    <AppSheet open={pick} onClose={() => setPick(false)} onPick={a => { add({ type: 'launch', app: a.id, name: a.name }); setPick(false); }} /></fieldset>;
}

function TileEditor({ tile, layout, onClose, onSave, onDelete }: { tile: Tile | null; layout: Layout; onClose: () => void; onSave: (t: Tile) => void; onDelete: (id: string) => void }) {
  const [t, set] = useState(tile); const [mons, setMons] = useState<Monitor[]>([]); const audio = useStore(s => s.audio); const kind = tile?.action.do;
  useEffect(() => { if (kind === 'shot' || kind === 'brightness') call<{ monitors: Monitor[] }>('display.list').then(r => setMons(r.monitors), () => {}); }, [kind]);
  if (!t) return null; const a = t.action, act = (x: Action) => set({ ...t, action: x }); const slide = a.do === 'volume' || a.do === 'brightness', sizes: Size[] = slide ? ['2x1', '4x1', ...(a.do === 'volume' ? ['2x2' as Size] : [])] : a.do === 'stat' ? ['1x1', '2x1', '2x2'] : ['1x1', '2x1', '2x2', '4x1'];
  const invalid = (a.do === 'keys' && !a.keys.length) || (a.do === 'macro' && (!a.steps.length || a.steps.some(s => (s.type === 'keys' && !s.keys.length) || (s.type === 'text' && !s.text))));
  return <Sheet open title="Edit button" onClose={onClose} action={<button className="txt strong" disabled={invalid} onClick={() => onSave({ ...t, label: t.label.trim() || 'Button' })}>Done</button>}>
    <label className="f">Label<input value={t.label} maxLength={32} onChange={e => set({ ...t, label: e.target.value })} /></label>
    <fieldset className="f"><legend>Size</legend><div className="seg">{sizes.map(s => <button type="button" key={s} aria-pressed={s === t.size} className={s === t.size ? 'on' : ''} onClick={() => set({ ...t, size: s })}>{({ '1x1': 'Small', '2x1': 'Wide', '2x2': 'Large', '4x1': 'Full row' })[s]}</button>)}</div></fieldset>
    <fieldset className="f"><legend>Colour</legend><div className="colors">{Object.entries(COLORS).map(([n, c]) => <button type="button" key={n} aria-label={n} aria-pressed={n === t.color} className={n === t.color ? 'on' : ''} style={{ background: c }} onClick={() => set({ ...t, color: n })} />)}</div></fieldset>
    {a.do === 'keys' && <fieldset className="f"><legend>Shortcut</legend><KeyPicker keys={a.keys} onChange={keys => act({ do: 'keys', keys })} /></fieldset>}
    {a.do === 'macro' && <MacroEditor steps={a.steps} onChange={steps => act({ do: 'macro', steps })} />}
    {(a.do === 'volume' || a.do === 'mute') && <fieldset className="f"><legend>Controls</legend><div className="keys">{[{ id: 'master', name: 'Main volume' }, { id: 'mic', name: 'Microphone' }, ...(audio?.apps ?? [])].map(x => <button type="button" key={x.id} className={x.id === a.target ? 'on' : ''} aria-pressed={x.id === a.target} onClick={() => set({ ...t, label: x.name, action: { ...a, target: x.id, name: x.name } })}>{x.name}</button>)}</div></fieldset>}
    {(a.do === 'shot' || a.do === 'brightness') && <fieldset className="f"><legend>Monitor</legend><div className="keys">{[{ id: '', name: 'Main monitor' }, ...mons.filter(m => !m.primary), ...(a.do === 'shot' ? [{ id: 'all', name: 'All monitors' }] : [])].map(m => <button type="button" key={m.id} className={m.id === a.monitor ? 'on' : ''} aria-pressed={m.id === a.monitor} onClick={() => act({ ...a, monitor: m.id })}>{m.name}</button>)}</div></fieldset>}
    {a.do === 'displayMode' && <fieldset className="f"><legend>Mode</legend><div className="keys">{Object.entries(MODES).map(([m, n]) => <button type="button" key={m} className={m === a.mode ? 'on' : ''} aria-pressed={m === a.mode} onClick={() => act({ do: 'displayMode', mode: m })}>{n}</button>)}</div></fieldset>}
    {a.do === 'profile' && <fieldset className="f"><legend>Switch to</legend><div className="keys">{layout.profiles.map(p => <button type="button" key={p.id} className={p.id === a.id ? 'on' : ''} aria-pressed={p.id === a.id} onClick={() => set({ ...t, label: p.name, icon: p.icon, action: { do: 'profile', id: p.id } })}>{p.name}</button>)}</div></fieldset>}
    {a.do === 'launch' && <button className="row" onClick={() => set({ ...t, icon: t.icon === 'app' ? 'Rocket' : 'app' })}>{t.icon === 'app' ? 'Use a symbol instead of the app’s artwork' : 'Use the app’s own artwork'}<ChevronRight size={18} /></button>}
    {a.do !== 'stat' && t.icon !== 'app' && <IconPicker value={t.icon} onChange={icon => set({ ...t, icon })} />}
    <button className="row danger" onClick={() => onDelete(t.id)}>Remove button<Trash2 size={18} /></button>
  </Sheet>;
}
export const MODES: Record<string, string> = { extend: 'Extend', clone: 'Duplicate', internal: 'PC screen only', external: 'Second screen only' };

function AddSheet({ open, layout, onClose, onAdd }: { open: boolean; layout: Layout; onClose: () => void; onAdd: (t: Tile) => void }) {
  const [apps, setApps] = useState(false); const mk = (label: string, icon: string, action: Action, size: Size = '1x1', color = 'violet') => onAdd({ id: uid(), size, label, icon, color, action });
  const items: [string, string, string, () => void][] = [
    ['Game or app', 'Rocket', 'Open something installed on your PC', () => setApps(true)], ['Shortcut', 'Keyboard', 'Press a key combination', () => mk('Shortcut', 'Keyboard', { do: 'keys', keys: [] })], ['Macro', 'Wand', 'Run several steps in order', () => mk('Macro', 'Wand', { do: 'macro', steps: [] })],
    ['Volume slider', 'Volume2', 'Main volume, mic or one app', () => mk('Main volume', 'Volume2', { do: 'volume', target: 'master', name: 'Main volume' }, '4x1')], ['Mute button', 'VolumeX', 'Mute the PC, mic or one app', () => mk('Mic', 'Mic', { do: 'mute', target: 'mic', name: 'Microphone' }, '1x1', 'rose')], ['Play / Pause', 'Play', 'Control whatever is playing', () => mk('Play / Pause', 'Play', { do: 'media', cmd: 'playpause' })], ['Next track', 'SkipForward', 'Skip forward', () => mk('Next', 'SkipForward', { do: 'media', cmd: 'next' })], ['Previous track', 'SkipBack', 'Go back', () => mk('Back', 'SkipBack', { do: 'media', cmd: 'prev' })],
    ['Screenshot', 'Camera', 'Save a picture of a monitor', () => mk('Screenshot', 'Camera', { do: 'shot', monitor: '' }, '1x1', 'orchid')], ['Brightness', 'Sun', 'For monitors that support DDC/CI', () => mk('Brightness', 'Sun', { do: 'brightness', monitor: '' }, '4x1', 'amber')], ['Display mode', 'Projector', 'Extend, duplicate or one screen', () => mk('Extend', 'Projector', { do: 'displayMode', mode: 'extend' }, '1x1', 'sky')], ['Displays off', 'MonitorOff', 'Until you move the mouse', () => mk('Displays off', 'MonitorOff', { do: 'displaysOff' }, '1x1', 'silver')], ['Lock PC', 'Lock', 'Show the Windows sign-in screen', () => mk('Lock PC', 'Lock', { do: 'lock' }, '1x1', 'rose')], ['Switch profile', 'LayoutGrid', 'Jump to another set of buttons', () => mk(layout.profiles[0].name, layout.profiles[0].icon, { do: 'profile', id: layout.profiles[0].id })]];
  return <><Sheet open={open} onClose={onClose} title="Add button"><div className="list">{items.map(([n, i, d, f]) => <button key={n} onClick={f}><i><Icon n={i} s={21} /></i><span><b>{n}</b><small>{d}</small></span></button>)}</div><h3>Live readings</h3><div className="keys">{(Object.keys(METRICS) as Metric[]).map(m => <button key={m} onClick={() => mk(METRICS[m], 'Activity', { do: 'stat', metric: m }, '2x1')}>{METRICS[m]}</button>)}</div></Sheet>
    <AppSheet open={apps} onClose={() => setApps(false)} onPick={a => { setApps(false); mk(a.name, 'app', { do: 'launch', app: a.id, name: a.name }); }} /></>;
}
function AppSheet({ open, onClose, onPick }: { open: boolean; onClose: () => void; onPick: (a: AppInfo) => void }) { return <Sheet open={open} onClose={onClose} title="Choose a game or app"><AppList onPick={onPick} /></Sheet>; }

export function AppList({ onPick, big }: { onPick: (a: AppInfo) => void; big?: boolean }) {
  const [apps, setApps] = useState<AppInfo[] | null>(null); const [q, setQ] = useState(''); const [err, setErr] = useState(''); const ready = useStore(s => s.phase === 'ready'); const load = (r = false) => { setErr(''); if (r) setApps(null); listApps(r).then(setApps, e => setErr(e.message)); };
  useLayoutEffect(() => { if (ready) load(); }, [ready]); const f = useMemo(() => apps?.filter(a => a.name.toLowerCase().includes(q.trim().toLowerCase())), [apps, q]); const games = f?.filter(a => a.source === 'steam' || a.source === 'epic') ?? [], rest = f?.filter(a => a.source === 'app' || a.source === 'custom') ?? [];
  const card = (a: AppInfo) => <motion.button key={a.id} className="appcard" whileTap={{ scale: .95 }} onClick={() => onPick(a)}><AppArt id={a.id} name={a.name} /><span>{a.name}</span>{a.shield && <em title={`Uses ${a.shield}`}><Shield size={12} aria-hidden /> {a.shield}</em>}</motion.button>;
  return <><div className="search"><Icon n="Search" s={18} /><input type="search" placeholder="Search" aria-label="Search games and apps" value={q} onChange={e => setQ(e.target.value)} /><button className="txt" onClick={() => load(true)}>Rescan</button></div>
    {err ? <p className="empty">{err}</p> : !f ? <p className="empty">Looking for games and apps…</p> : !f.length ? <p className="empty">{q ? `Nothing matches “${q}”.` : 'No games or apps found.'}</p> : <AnimatePresence>{games.length > 0 && <div key="g"><h3>Games</h3><div className={`apps ${big ? 'covers' : ''}`}>{games.map(card)}</div></div>}{rest.length > 0 && <div key="a"><h3>Apps</h3><div className="apps small">{rest.map(card)}</div></div>}</AnimatePresence>}</>;
}
