import { useEffect, useRef, useState } from 'react';
import { ChevronRight } from 'lucide-react';
import { call, run, subscribe, toast, useStore, type Monitor, type Stats } from './conn';
import type { Metric } from './model'; import { MODES } from './Deck'; import { Sheet, Slider, Toggle } from './ui';

const GB = 1073741824;
export function reading(s: Stats | null, m: Metric): { v: number | null; text: string; unit: string; f: number } {
  const n = (v: number | null | undefined, unit: string, max: number, d = 0) => v == null ? { v: null, text: '', unit: '', f: 0 } : { v, text: v.toFixed(d), unit, f: Math.max(0, Math.min(1, v / max)) };
  if (!s) return { v: null, text: '', unit: '', f: 0 };
  switch (m) {
    case 'cpu': return n(s.cpu.load, '%', 100); case 'gpu': return n(s.gpu.load, '%', 100); case 'ram': return n(s.ram.used / GB, ' GB', s.ram.total / GB, 1);
    case 'cpuTemp': return n(s.cpu.temp, '°C', 100); case 'gpuTemp': return n(s.gpu.temp, '°C', 110); case 'gpuHot': return n(s.gpu.hot, '°C', 110);
    case 'vram': return n(s.gpu.vram == null ? null : s.gpu.vram / GB, ' GB', s.gpu.vramTotal ? s.gpu.vramTotal / GB : 16, 1); case 'gpuPower': return n(s.gpu.power, ' W', 350);
  }
}

export function PcPage() {
  useEffect(() => subscribe({ stats: 1500, guard: 2000 }), []); const s = useStore(x => x.stats); const perms = useStore(x => x.device?.perms ?? []); const hist = useRef<{ cpu: number[]; gpu: number[] }>({ cpu: [], gpu: [] });
  const last = useRef<Stats | null>(null); if (s && s !== last.current) { last.current = s; for (const k of ['cpu', 'gpu'] as const) { hist.current[k].push(s[k].load ?? 0); if (hist.current[k].length > 40) hist.current[k].shift(); } }
  return <div className="page"><h1>PC</h1>
    {!perms.includes('monitor') ? <p className="empty">Monitoring is turned off for this phone.</p> : <>
      <Card title="Graphics" sub={s?.gpu.name} load={s?.gpu.load} hist={hist.current.gpu} rows={[['Temperature', f(s?.gpu.temp, '°C')], ['Hotspot', f(s?.gpu.hot, '°C')], ['Memory temp', f(s?.gpu.memTemp, '°C')], ['Clock', f(s?.gpu.clock, ' MHz')], ['Power', f(s?.gpu.power, ' W')], ['Fan', f(s?.gpu.fan, ' rpm')], ['Video memory', s?.gpu.vram == null ? null : `${(s.gpu.vram / GB).toFixed(1)}${s.gpu.vramTotal ? ' / ' + (s.gpu.vramTotal / GB).toFixed(0) : ''} GB`]]} />
      <Card title="Processor" sub={s?.cpu.name} load={s?.cpu.load} hist={hist.current.cpu} rows={[['Clock', s?.cpu.clock ? (s.cpu.clock / 1000).toFixed(2) + ' GHz' : null], ['Temperature', f(s?.cpu.temp, '°C')], ['Board sensor', f(s?.zone, '°C')]]}>{s && s.cpu.temp == null && <p className="hint">Reading Ryzen temperatures needs a hardware driver, and anti-cheats block those, so TouchLink doesn't install one. If you run HWiNFO with Shared Memory Support on, the temperature appears here.</p>}</Card>
      <section className="card"><header><div><h2>Memory</h2></div><strong>{s ? <>{(s.ram.used / GB).toFixed(1)}<small> / {(s.ram.total / GB).toFixed(0)} GB</small></> : '…'}</strong></header><i className="meter"><b style={{ transform: `scaleX(${s ? s.ram.used / s.ram.total : 0})` }} /></i></section></>}
    {perms.includes('display') && <Displays />}<PhoneSettings />
  </div>;
}
const f = (v: number | null | undefined, u: string) => v == null ? null : Math.round(v) + u;
function Card({ title, sub, load, hist, rows, children }: { title: string; sub?: string; load?: number | null; hist: number[]; rows: [string, string | null][]; children?: React.ReactNode }) {
  const pts = hist.map((v, i) => `${(40 - hist.length + i) * (300 / 39)},${46 - v * .42}`); const shown = rows.filter(r => r[1] !== null);
  return <section className="card"><header><div><h2>{title}</h2><p>{sub ?? ' '}</p></div><strong>{load == null ? '–' : Math.round(load)}<small>%</small></strong></header>
    <svg viewBox="0 0 300 48" preserveAspectRatio="none" className="spark" role="img" aria-label={`${title} load over the last minute`}>{pts.length > 1 && <><polygon points={`${pts[0].split(',')[0]},48 ${pts.join(' ')} 300,48`} /><polyline points={pts.join(' ')} vectorEffect="non-scaling-stroke" /></>}</svg>
    {shown.length > 0 && <dl>{shown.map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}</dl>}{children}</section>;
}

const INPUTS: [number, string][] = [[15, 'DisplayPort 1'], [16, 'DisplayPort 2'], [17, 'HDMI 1'], [18, 'HDMI 2'], [27, 'USB-C']];
function Displays() {
  const [m, setM] = useState<Monitor[] | null>(null); const [inp, setInp] = useState<Monitor | null>(null); const ready = useStore(s => s.phase === 'ready');
  const load = () => call<{ monitors: Monitor[] }>('display.list').then(r => setM(r.monitors), () => setM([])); useEffect(() => { if (ready) load(); }, [ready]);
  const put = (x: Monitor, what: 'brightness' | 'contrast', v: number) => { setM(l => l && l.map(y => y.id === x.id && y[what] ? { ...y, [what]: { ...y[what]!, cur: v * y[what]!.max } } : y)); run('display.set', { id: x.id, what, v }); };
  return <><h2 className="sec">Displays</h2>{m === null ? <p className="empty">Asking your monitors…</p> : m.map(x => <section className="card" key={x.id}><header><div><h2>{x.name}</h2><p>{x.w} × {x.h}{x.primary ? ', main display' : ''}</p></div></header>
    {x.brightness && <Slider label={`${x.name} brightness`} value={x.brightness.cur / x.brightness.max} onChange={v => put(x, 'brightness', v)}><span>Brightness</span></Slider>}{x.contrast && <Slider label={`${x.name} contrast`} value={x.contrast.cur / x.contrast.max} onChange={v => put(x, 'contrast', v)}><span>Contrast</span></Slider>}
    {!x.ddc && <p className="hint">This monitor isn't accepting remote brightness or input control. If it supports DDC/CI, turn that on in the monitor's own menu.</p>}
    <div className="keys">{x.input != null && <button onClick={() => setInp(x)}>Switch input</button>}{!x.primary && <button onClick={() => run('display.primary', { id: x.id }).then(() => setTimeout(load, 900))}>Make main display</button>}</div></section>)}
    <div className="keys">{Object.entries(MODES).map(([k, n]) => <button key={k} onClick={() => run('display.mode', { mode: k }).then(() => setTimeout(load, 1800))}>{n}</button>)}<button onClick={() => run('display.off')}>Turn displays off</button></div>
    <Sheet open={!!inp} onClose={() => setInp(null)} title="Switch input"><p className="hint">{inp?.name} will leave this PC's picture. Use the monitor's buttons or this screen to switch back. Not every monitor has every input.</p><div className="list">{INPUTS.map(([v, n]) => <button key={v} onClick={() => { run('display.set', { id: inp!.id, what: 'input', v }).then(r => r.ok && toast('Switched to ' + n)); setInp(null); }}><span><b>{n}</b>{inp?.input === v && <small>Current input</small>}</span></button>)}</div></Sheet></>;
}

let lock: { release: () => Promise<void> } | null = null; const wantAwake = () => { try { return localStorage.getItem('awake') === '1'; } catch { return false; } };
export async function applyAwake() { try { if (wantAwake() && !document.hidden) lock = await navigator.wakeLock.request('screen'); else { await lock?.release(); lock = null; } } catch { /* unsupported or low-power mode */ } }
function PhoneSettings() {
  const d = useStore(s => s.device), pc = useStore(s => s.pc); const [awake, setAwake] = useState(wantAwake); const [sure, setSure] = useState(false);
  return <><h2 className="sec">This phone</h2><section className="card rows"><div className="row"><span>Connected to<small>{pc} as {d?.name}</small></span></div><div className="row"><span>Keep screen on<small>Uses more battery</small></span><Toggle label="Keep screen on" on={awake} onChange={v => { setAwake(v); try { localStorage.setItem('awake', v ? '1' : '0'); } catch { /* private mode */ } applyAwake(); }} /></div>
    <button className="row danger" onClick={() => sure ? run('device.forget') : setSure(true)}>{sure ? 'Tap again to unpair this phone' : 'Unpair this phone'}<ChevronRight size={18} /></button></section></>;
}
