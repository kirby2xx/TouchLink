import { useEffect, useRef, useState, type ReactNode } from 'react';
import { AnimatePresence, motion } from 'motion/react';
import * as L from 'lucide-react';
import { appIcon, useStore } from './conn';

export const ICONS = { Activity: L.Activity, AppWindow: L.AppWindow, Bell: L.Bell, Bookmark: L.Bookmark, Briefcase: L.Briefcase, Camera: L.Camera, Chrome: L.Globe, Clapperboard: L.Clapperboard, Clipboard: L.Clipboard, Code: L.Code, Copy: L.Copy, Crop: L.Crop, Crosshair: L.Crosshair, Disc: L.Disc3, Film: L.Film, Flame: L.Flame, Folder: L.Folder, Gamepad2: L.Gamepad2, Ghost: L.Ghost, Headphones: L.Headphones, Heart: L.Heart, Home: L.Home, Image: L.Image, Keyboard: L.Keyboard, LayoutGrid: L.LayoutGrid, Lightbulb: L.Lightbulb, ListChecks: L.ListChecks, Lock: L.Lock, Mail: L.Mail, Maximize: L.Maximize, MessageCircle: L.MessageCircle, Mic: L.Mic, Monitor: L.Monitor, MonitorOff: L.MonitorOff, Moon: L.Moon, Mouse: L.Mouse, Music: L.Music, PanelLeft: L.PanelLeft, PanelRight: L.PanelRight, Pause: L.Pause, Pencil: L.Pencil, Phone: L.Phone, Play: L.Play, Power: L.Power, Projector: L.Projector, Radio: L.Radio, Rocket: L.Rocket, Save: L.Save, Scissors: L.Scissors, Search: L.Search, Shield: L.Shield, SkipBack: L.SkipBack, SkipForward: L.SkipForward, Sparkles: L.Sparkles, Square: L.Square, Star: L.Star, Sun: L.Sun, Swords: L.Swords, Terminal: L.SquareTerminal, Trash: L.Trash2, Trophy: L.Trophy, Tv: L.Tv, Undo2: L.Undo2, Video: L.Video, Volume2: L.Volume2, VolumeX: L.VolumeX, Wand: L.Wand2, Wifi: L.Wifi, Zap: L.Zap } as Record<string, L.LucideIcon>;
export function Icon({ n, s = 24 }: { n: string; s?: number }) { const C = ICONS[n] ?? L.Sparkles; return <C size={s} strokeWidth={1.9} aria-hidden />; }

export function AppArt({ id, name, className = '' }: { id: string; name: string; className?: string }) {
  const [src, set] = useState<string | null>(null); const ref = useRef<HTMLSpanElement>(null); const ready = useStore(s => s.phase === 'ready');
  useEffect(() => { // only fetch artwork that scrolls into view
    if (!ready || src) return; let live = true;
    const o = new IntersectionObserver(e => { if (e.some(x => x.isIntersecting)) { o.disconnect(); appIcon(id).then(i => live && set(i), () => {}); } }, { rootMargin: '200px' });
    if (ref.current) o.observe(ref.current); return () => { live = false; o.disconnect(); };
  }, [id, ready, src]);
  return <span ref={ref} className={`art ${id.startsWith('steam:') ? 'cover' : ''} ${className}`}>{src ? <img src={src} alt="" draggable={false} /> : <b aria-hidden>{name.slice(0, 1).toUpperCase()}</b>}</span>;
}

/** Slider that follows the finger instantly and reports at most ~16 times a second. */
export function Slider({ value, onChange, label, disabled, vertical, children }: { value: number | null; onChange: (v: number) => void; label: string; disabled?: boolean; vertical?: boolean; children?: ReactNode }) {
  const [drag, setDrag] = useState<number | null>(null); const el = useRef<HTMLDivElement>(null); const last = useRef(0); const tail = useRef(0); const hold = useRef(0);
  const v = drag ?? value ?? 0;
  const emit = (x: number, force = false) => { clearTimeout(tail.current); const n = Date.now(); if (force || n - last.current > 60) { last.current = n; onChange(x); } else tail.current = window.setTimeout(() => { last.current = Date.now(); onChange(x); }, 60); };
  const at = (e: React.PointerEvent) => { const r = el.current!.getBoundingClientRect(); return Math.max(0, Math.min(1, vertical ? 1 - (e.clientY - r.top) / r.height : (e.clientX - r.left) / r.width)); };
  const move = (e: React.PointerEvent) => { const x = Math.round(at(e) * 100) / 100; if (x !== drag) { setDrag(x); emit(x); } };
  const end = () => { if (drag === null) return; emit(drag, true); clearTimeout(hold.current); hold.current = window.setTimeout(() => setDrag(null), 1300); }; // hold until the PC echoes the new value
  return <div ref={el} className={`slider ${vertical ? 'v' : ''}`} role="slider" tabIndex={disabled ? -1 : 0} aria-label={label} aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(v * 100)} aria-disabled={disabled}
    onPointerDown={e => { if (disabled) return; clearTimeout(hold.current); e.currentTarget.setPointerCapture(e.pointerId); move(e); }} onPointerMove={e => { if (e.currentTarget.hasPointerCapture(e.pointerId)) move(e); }} onPointerUp={end} onPointerCancel={end}
    onKeyDown={e => { const d = e.key === 'ArrowRight' || e.key === 'ArrowUp' ? .05 : e.key === 'ArrowLeft' || e.key === 'ArrowDown' ? -.05 : 0; if (d && !disabled) { e.preventDefault(); const x = Math.max(0, Math.min(1, v + d)); setDrag(x); emit(x, true); clearTimeout(hold.current); hold.current = window.setTimeout(() => setDrag(null), 1300); } }}>
    <span className="fill" style={vertical ? { transform: `scaleY(${v})` } : { transform: `scaleX(${v})` }} /><span className="on">{children}<em>{value === null && drag === null ? '–' : Math.round(v * 100)}</em></span>
  </div>;
}

export function Sheet({ open, onClose, title, children, action }: { open: boolean; onClose: () => void; title: string; children: ReactNode; action?: ReactNode }) {
  useEffect(() => { if (!open) return; const k = (e: KeyboardEvent) => e.key === 'Escape' && onClose(); addEventListener('keydown', k); return () => removeEventListener('keydown', k); }, [open, onClose]);
  return <AnimatePresence>{open && <motion.div className="scrim" initial={{ opacity: 0 }} animate={{ opacity: 1 }} exit={{ opacity: 0 }} onClick={onClose}>
    <motion.section className="sheet" role="dialog" aria-modal aria-label={title} initial={{ y: '100%' }} animate={{ y: 0 }} exit={{ y: '100%' }} transition={{ type: 'spring', stiffness: 420, damping: 40 }} onClick={e => e.stopPropagation()}>
      <header><button className="txt" onClick={onClose}>Close</button><h2>{title}</h2><span>{action}</span></header><div className="body">{children}</div>
    </motion.section></motion.div>}</AnimatePresence>;
}
export const Toggle = ({ on, onChange, label }: { on: boolean; onChange: (v: boolean) => void; label: string }) => <button className={`toggle ${on ? 'on' : ''}`} role="switch" aria-checked={on} aria-label={label} onClick={() => onChange(!on)}><i /></button>;
export function Toast() { const t = useStore(s => s.toast); return <div className="toasts" role="status"><AnimatePresence>{t && <motion.div key={t.id} className={`toast ${t.bad ? 'bad' : ''}`} initial={{ opacity: 0, y: -18, scale: .96 }} animate={{ opacity: 1, y: 0, scale: 1 }} exit={{ opacity: 0, y: -12 }}>{t.text}</motion.div>}</AnimatePresence></div>; }
export function GuardBar() { const g = useStore(s => s.guard); return <AnimatePresence initial={false}>{g && <motion.div className="guard" initial={{ height: 0, opacity: 0 }} animate={{ height: 'auto', opacity: 1 }} exit={{ height: 0, opacity: 0 }}><p><L.ShieldCheck size={18} aria-hidden /><span><b>Game Guard is on.</b> {g} is running, so mouse, keys, macros, live view and screenshots are paused.</span></p></motion.div>}</AnimatePresence>; }
