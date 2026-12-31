import { useEffect, useRef, useState } from 'react';
import jsQR from 'jsqr'; import { ScanLine, Share, SquarePlus } from 'lucide-react';
import { pairWith, useStore } from './conn'; import { Sheet } from './ui';

const standalone = () => matchMedia('(display-mode: standalone)').matches || (navigator as { standalone?: boolean }).standalone === true;
const codeIn = (s: string) => /[#&]c=([A-Z0-9]{8})\b/i.exec(s)?.[1]?.toUpperCase();

export function Pair() {
  const { phase, error } = { phase: useStore(s => s.phase), error: useStore(s => s.error) }; const ios = /iPhone|iPad/.test(navigator.userAgent);
  const [skip, setSkip] = useState(false); const [code, setCode] = useState(() => codeIn(location.hash) ?? ''); const [name, setName] = useState(ios ? 'My iPhone' : 'My phone'); const [scan, setScan] = useState(false);
  const go = (c: string) => { history.replaceState(null, '', location.pathname); pairWith(c, name); };
  if (ios && !standalone() && !skip) return <main className="pair"><img src="/icon-192.png" width={84} height={84} alt="" /><h1>Add TouchLink to your Home Screen</h1><p>Your iPhone trusts your PC. Install the app before pairing, because the Home Screen app keeps its own login.</p>
    <ol className="steps"><li><Share size={22} aria-hidden /><span>Tap <b>Share</b> in Safari</span></li><li><SquarePlus size={22} aria-hidden /><span>Choose <b>Add to Home Screen</b></span></li><li><img src="/icon-192.png" width={24} height={24} alt="" /><span>Open <b>TouchLink</b> from your Home Screen</span></li></ol>
    <button className="txt" onClick={() => setSkip(true)}>Use it in Safari instead</button></main>;
  return <main className="pair"><img src="/icon-192.png" width={84} height={84} alt="" /><h1>Pair with your PC</h1><p>On your PC, open TouchLink and choose <b>Pair</b>. Scan the code there, or type the 8 characters.</p>
    <button className="big" onClick={() => setScan(true)}><ScanLine size={22} aria-hidden /> Scan the code</button>
    <form onSubmit={e => { e.preventDefault(); go(code); }}>
      <label>Code<input className="code" value={code} onChange={e => setCode(e.target.value.toUpperCase().replace(/[^A-Z0-9]/g, '').slice(0, 8))} autoCapitalize="characters" autoComplete="off" autoCorrect="off" spellCheck={false} placeholder="ABCD2345" /></label>
      <label>Name for this phone<input value={name} maxLength={40} onChange={e => setName(e.target.value)} /></label>
      {error && <p className="err" role="alert">{error}</p>}
      <button className="big second" disabled={code.length !== 8 || phase === 'pairing'}>{phase === 'pairing' ? 'Pairing…' : 'Pair'}</button>
    </form>
    <Sheet open={scan} onClose={() => setScan(false)} title="Scan the code">{scan && <Scanner onCode={c => { setScan(false); setCode(c); go(c); }} />}</Sheet></main>;
}

function Scanner({ onCode }: { onCode: (c: string) => void }) {
  const v = useRef<HTMLVideoElement>(null); const [err, setErr] = useState(''); const cb = useRef(onCode); cb.current = onCode;
  useEffect(() => {
    let live = true, s: MediaStream | undefined, t = 0; const cv = document.createElement('canvas'), cx = cv.getContext('2d', { willReadFrequently: true })!;
    const tick = () => { const e = v.current; if (!live || !e) return; if (e.videoWidth) { const k = Math.min(1, 640 / e.videoWidth); cv.width = e.videoWidth * k; cv.height = e.videoHeight * k; cx.drawImage(e, 0, 0, cv.width, cv.height); const r = jsQR(cx.getImageData(0, 0, cv.width, cv.height).data, cv.width, cv.height, { inversionAttempts: 'dontInvert' }); const c = r && codeIn(r.data); if (c) { live = false; cb.current(c); return; } } t = window.setTimeout(tick, 160); };
    (navigator.mediaDevices?.getUserMedia({ video: { facingMode: 'environment' } }) ?? Promise.reject()).then(m => { s = m; if (!live) return m.getTracks().forEach(x => x.stop()); v.current!.srcObject = m; v.current!.play().catch(() => {}); tick(); }, () => setErr("TouchLink can't use the camera. Type the 8 characters instead."));
    return () => { live = false; clearTimeout(t); s?.getTracks().forEach(x => x.stop()); };
  }, []);
  return err ? <p className="err">{err}</p> : <video ref={v} className="scan" playsInline muted />;
}
