import { useEffect, useState } from 'react'; import { createRoot } from 'react-dom/client';
import { AnimatePresence, MotionConfig, motion } from 'motion/react'; import { AudioLines, Cpu, Gamepad2, LayoutGrid, MousePointer2, WifiOff } from 'lucide-react';
import { isDesktop, reconnect, run, start, subscribe, toast, useStore } from './conn'; import { AppList, Deck } from './Deck'; import { AudioPage } from './Audio'; import { Desktop } from './Desktop'; import { Pair } from './Pair'; import { Remote } from './Remote'; import { PcPage, applyAwake } from './Stats'; import { GuardBar, Toast } from './ui'; import './app.css';

function AppsPage() { useEffect(() => subscribe({ guard: 3000 }), []); const can = useStore(s => s.device?.perms.includes('launch') ?? false); return <div className="page"><h1>Games and apps</h1>{can ? <AppList big onPick={a => run('apps.launch', { id: a.id }).then(r => r.ok && toast('Opening ' + a.name))} /> : <p className="empty">Opening apps is turned off for this phone.</p>}</div>; }
const TABS = [['Deck', LayoutGrid, Deck], ['Apps', Gamepad2, AppsPage], ['Audio', AudioLines, AudioPage], ['Remote', MousePointer2, Remote], ['PC', Cpu, PcPage]] as const;
function Phone() {
  const phase = useStore(s => s.phase), device = useStore(s => s.device), pc = useStore(s => s.pc); const [tab, setTab] = useState(0); const Page = TABS[tab][2];
  useEffect(() => { applyAwake(); document.addEventListener('visibilitychange', applyAwake); return () => document.removeEventListener('visibilitychange', applyAwake); }, []);
  if (phase === 'unpaired' || phase === 'pairing') return <><Pair /><Toast /></>;
  if (!device) return <main className="pair"><img src="/icon-192.png" width={84} height={84} alt="" />{phase === 'offline' ? <><h1>Can't reach your PC</h1><p>Check that it's on, TouchLink is running, and this iPhone is on the same Wi-Fi.</p><button className="big" onClick={reconnect}>Try again</button></> : <p role="status">Connecting…</p>}</main>;
  return <div className="app"><AnimatePresence>{phase !== 'ready' && <motion.button className="offline" initial={{ opacity: 0 }} animate={{ opacity: 1, transition: { delay: .7 } }} exit={{ opacity: 0 }} onClick={reconnect}><WifiOff size={16} aria-hidden /> Reconnecting to {pc || 'your PC'}…</motion.button>}</AnimatePresence><GuardBar />
    <div className={`scroll ${tab === 3 ? 'fixed' : ''}`} key={tab}><motion.div className="fade" initial={{ opacity: 0, y: 8 }} animate={{ opacity: 1, y: 0 }} transition={{ duration: .18 }}><Page /></motion.div></div>
    <nav className="tabs" aria-label="Main">{TABS.map(([n, I], i) => <button key={n} aria-current={i === tab ? 'page' : undefined} className={i === tab ? 'on' : ''} onClick={() => setTab(i)}>{i === tab && <motion.i layoutId="tab" transition={{ type: 'spring', stiffness: 500, damping: 38 }} />}<I size={23} strokeWidth={1.9} aria-hidden /><span>{n}</span></button>)}</nav><Toast /></div>;
}
start(); if (!isDesktop && 'serviceWorker' in navigator && location.protocol === 'https:') navigator.serviceWorker.register('/sw.js').catch(() => {});
createRoot(document.getElementById('root')!).render(<MotionConfig reducedMotion="user">{isDesktop ? <Desktop /> : <Phone />}</MotionConfig>);
