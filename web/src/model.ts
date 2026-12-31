import { call, run, get, set, toast } from './conn';

export type Step = { type: 'keys'; keys: string[] } | { type: 'text'; text: string } | { type: 'wait'; ms: number } | { type: 'launch'; app: string; name: string } | { type: 'media'; cmd: string } | { type: 'click'; button: string } | { type: 'mute'; app: string };
export type Action =
  | { do: 'launch'; app: string; name: string } | { do: 'keys'; keys: string[] } | { do: 'macro'; steps: Step[] } | { do: 'media'; cmd: 'playpause' | 'next' | 'prev' | 'stop' }
  | { do: 'volume'; target: string; name: string } | { do: 'mute'; target: string; name: string } | { do: 'stat'; metric: Metric }
  | { do: 'shot'; monitor: string } | { do: 'lock' } | { do: 'displaysOff' } | { do: 'displayMode'; mode: string } | { do: 'brightness'; monitor: string } | { do: 'profile'; id: string };
export type Metric = 'cpu' | 'gpu' | 'ram' | 'cpuTemp' | 'gpuTemp' | 'gpuHot' | 'vram' | 'gpuPower';
export type Size = '1x1' | '2x1' | '2x2' | '4x1';
export type Tile = { id: string; size: Size; label: string; icon: string; color: string; action: Action };
export type Profile = { id: string; name: string; icon: string; tiles: Tile[] };
export type Layout = { profiles: Profile[] };

export const uid = () => Math.random().toString(36).slice(2, 10);
export const COLORS: Record<string, string> = { violet: '#a855f7', indigo: '#7c6cff', orchid: '#e879f9', rose: '#fb7185', amber: '#fbbf24', mint: '#34d399', sky: '#38bdf8', silver: '#cbc4d8' };
export const METRICS: Record<Metric, string> = { cpu: 'CPU load', gpu: 'GPU load', ram: 'Memory', cpuTemp: 'CPU temp', gpuTemp: 'GPU temp', gpuHot: 'GPU hotspot', vram: 'Video memory', gpuPower: 'GPU power' };

const T = (size: Size, label: string, icon: string, color: string, action: Action): Tile => ({ id: uid(), size, label, icon, color, action });
const K = (label: string, icon: string, color: string, ...keys: string[]) => T('1x1', label, icon, color, { do: 'keys', keys });
const play = () => [T('1x1', 'Back', 'SkipBack', 'violet', { do: 'media', cmd: 'prev' }), T('2x1', 'Play / Pause', 'Play', 'violet', { do: 'media', cmd: 'playpause' }), T('1x1', 'Next', 'SkipForward', 'violet', { do: 'media', cmd: 'next' })];
const vol = (size: Size = '4x1') => T(size, 'Main volume', 'Volume2', 'violet', { do: 'volume', target: 'master', name: 'Main volume' });
const stat = (m: Metric, color: string) => T('2x1', METRICS[m], 'Activity', color, { do: 'stat', metric: m });
export const defaults = (): Layout => ({
  profiles: [
    { id: 'gaming', name: 'Gaming', icon: 'Gamepad2', tiles: [stat('gpu', 'violet'), stat('gpuTemp', 'rose'), stat('cpu', 'indigo'), stat('ram', 'orchid'), vol(), T('1x1', 'Mic', 'Mic', 'rose', { do: 'mute', target: 'mic', name: 'Microphone' }), T('1x1', 'Screenshot', 'Camera', 'orchid', { do: 'shot', monitor: '' }), K('Record', 'Video', 'rose', 'win', 'alt', 'r'), K('Game Bar', 'LayoutGrid', 'indigo', 'win', 'g'), ...play()] },
    { id: 'work', name: 'Productivity', icon: 'Briefcase', tiles: [K('Copy', 'Copy', 'violet', 'ctrl', 'c'), K('Paste', 'Clipboard', 'violet', 'ctrl', 'v'), K('Undo', 'Undo2', 'indigo', 'ctrl', 'z'), K('Save', 'Save', 'mint', 'ctrl', 's'), K('Snap left', 'PanelLeft', 'indigo', 'win', 'left'), K('Snap right', 'PanelRight', 'indigo', 'win', 'right'), K('Windows', 'AppWindow', 'orchid', 'win', 'tab'), K('Desktop', 'Monitor', 'orchid', 'win', 'd'), K('Snip', 'Crop', 'sky', 'win', 'shift', 's'), K('Files', 'Folder', 'amber', 'win', 'e'), K('Tasks', 'ListChecks', 'silver', 'ctrl', 'shift', 'esc'), T('1x1', 'Lock PC', 'Lock', 'rose', { do: 'lock' }), vol()] },
    { id: 'media', name: 'Entertainment', icon: 'Clapperboard', tiles: [T('1x1', 'Back', 'SkipBack', 'violet', { do: 'media', cmd: 'prev' }), T('2x2', 'Play / Pause', 'Play', 'violet', { do: 'media', cmd: 'playpause' }), T('1x1', 'Next', 'SkipForward', 'violet', { do: 'media', cmd: 'next' }), T('1x1', 'Mute', 'VolumeX', 'rose', { do: 'mute', target: 'master', name: 'Main volume' }), K('Full screen', 'Maximize', 'indigo', 'f11'), vol(), T('4x1', 'Brightness', 'Sun', 'amber', { do: 'brightness', monitor: '' }), T('2x1', 'Displays off', 'MonitorOff', 'silver', { do: 'displaysOff' }), T('2x1', 'Second screen', 'Projector', 'sky', { do: 'displayMode', mode: 'external' })] }
  ]
});
export const currentLayout = (l: unknown): Layout => (l && Array.isArray((l as Layout).profiles) && (l as Layout).profiles.length ? (l as Layout) : fallback);
const fallback = defaults();

export async function saveLayout(layout: Layout) {
  try { const rev = await call<number>('layout.save', { layout, rev: get().rev }); set({ layout, rev }); return true; }
  catch (e) { toast((e as Error).message, true); return false; }
}

/** Which permission each action needs, and whether Game Guard pauses it. */
export const permFor = (a: Action) => ({ launch: 'launch', keys: 'input', macro: 'input', media: 'audio', volume: 'audio', mute: 'audio', stat: 'monitor', shot: 'screenshot', lock: 'system', displaysOff: 'display', displayMode: 'display', brightness: 'display', profile: '' })[a.do];
export const guarded = (a: Action) => a.do === 'keys' || a.do === 'macro' || a.do === 'shot';

export function perform(a: Action, h: { profile: (id: string) => void; shot: (r: { file: string; preview: string }) => void }) {
  switch (a.do) {
    case 'launch': return run('apps.launch', { id: a.app }).then(r => { if (r.ok) toast('Opening ' + a.name); return r; });
    case 'keys': return run('keys', { keys: a.keys });
    case 'macro': return run('macro.run', { steps: a.steps });
    case 'media': return run('media', { k: a.cmd });
    case 'mute': return run('audio.set', { id: a.target, toggle: true });
    case 'shot': return run('shot', { id: a.monitor }).then(r => { if (r.ok) h.shot(r.r); return r; });
    case 'lock': return run('system.lock');
    case 'displaysOff': return run('display.off');
    case 'displayMode': return run('display.mode', { mode: a.mode });
    case 'profile': h.profile(a.id); return Promise.resolve({ ok: true });
  }
}
export const cap = (k: string) => ({ win: 'Win', ctrl: 'Ctrl', alt: 'Alt', shift: 'Shift', esc: 'Esc', left: '←', right: '→', up: '↑', down: '↓', printscreen: 'PrtSc', pageup: 'PgUp', pagedown: 'PgDn', backspace: '⌫' } as Record<string, string>)[k] ?? (k.length === 1 ? k.toUpperCase() : k[0].toUpperCase() + k.slice(1));
