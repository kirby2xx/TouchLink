import { useEffect } from 'react';
import { Mic, MicOff, Volume2, VolumeX } from 'lucide-react';
import { run, subscribe, useStore } from './conn'; import { Icon, Slider } from './ui';

export function AudioPage() {
  useEffect(() => subscribe({ audio: 1000, guard: 3000 }), []); const a = useStore(s => s.audio), ready = useStore(s => s.phase === 'ready'), can = useStore(s => s.device?.perms.includes('audio') ?? false);
  const row = (id: string, name: string, l: { vol: number; mute: boolean } | null, on: React.ReactNode, off: React.ReactNode, active = true) => <div className={`mix ${l?.mute ? 'mute' : ''} ${active ? '' : 'idle'}`} key={id}><button className="mutebtn" aria-label={l?.mute ? `Unmute ${name}` : `Mute ${name}`} aria-pressed={!!l?.mute} disabled={!l} onClick={() => run('audio.set', { id, toggle: true })}>{l?.mute ? off : on}</button><Slider label={name} value={l?.vol ?? null} disabled={!l} onChange={v => run('audio.set', { id, vol: v })}><span>{name}</span></Slider></div>;
  return <div className="page"><h1>Audio</h1>{!can ? <p className="empty">Audio control is turned off for this phone.</p> : <>
    <div className="transport">{([['prev', 'SkipBack', 'Previous track'], ['playpause', 'Play', 'Play or pause'], ['next', 'SkipForward', 'Next track']] as const).map(([k, i, n]) => <button key={k} aria-label={n} className={k === 'playpause' ? 'main' : ''} onClick={() => run('media', { k })}><Icon n={i} s={k === 'playpause' ? 30 : 24} /></button>)}</div>
    {row('master', 'Main volume', a?.master ?? null, <Volume2 size={21} />, <VolumeX size={21} />)}{row('mic', a && !a.mic ? 'No microphone' : 'Microphone', a?.mic ?? null, <Mic size={21} />, <MicOff size={21} />)}
    <h2 className="sec">Apps</h2>{a?.apps.map(x => row(x.id, x.name, x, <b>{x.name[0]?.toUpperCase()}</b>, <VolumeX size={20} />, x.active))}{a && !a.apps.length && <p className="empty">Apps appear here when they play sound.</p>}{!a && ready && <p className="empty">Reading the mixer…</p>}</>}</div>;
}
