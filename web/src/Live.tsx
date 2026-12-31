import { useEffect, useRef, useState } from 'react';
import { ack, call, live, useStore } from './conn';

/** The PC's screen with its pointer on top. Sized by its parent; the PC sends only the part being looked at. */
export function LiveView({ monitor, zoom }: { monitor: string; zoom: number }) {
  const box = useRef<HTMLDivElement>(null), cv = useRef<HTMLCanvasElement>(null), arrow = useRef<HTMLDivElement>(null); const ready = useStore(s => s.phase === 'ready'); const [why, setWhy] = useState<string | null>('Loading your screen…'); const want = useRef({ monitor, zoom }); want.current = { monitor, zoom };
  const view = () => { const b = box.current!; return { id: want.current.monitor, zoom: want.current.zoom, aspect: b.clientWidth / Math.max(1, b.clientHeight), px: Math.round(b.clientWidth * Math.min(3, devicePixelRatio)) }; };
  useEffect(() => {
    if (!ready) return; let on = true, seen = false, crop = [0, 0, 1, 1], rect = [0, 0, 0, 0], cur: [number, number] | null = null, img: ImageBitmap | null = null, busy = false, waiting: ArrayBuffer | null = null;
    const point = () => { const a = arrow.current; if (!a) return; const x = cur ? (cur[0] - crop[0]) / crop[2] : -1, y = cur ? (cur[1] - crop[1]) / crop[3] : -1; const vis = !!cur && seen && x >= -.02 && x <= 1.02 && y >= -.02 && y <= 1.02; a.style.opacity = vis ? '1' : '0'; if (vis) a.style.transform = `translate3d(${rect[0] + x * rect[2]}px,${rect[1] + y * rect[3]}px,0)`; };
    const draw = () => {
      const c = cv.current, b = box.current; if (!c || !b || !img) return; const d = Math.min(3, devicePixelRatio), W = b.clientWidth, H = b.clientHeight; if (c.width !== Math.round(W * d) || c.height !== Math.round(H * d)) { c.width = Math.round(W * d); c.height = Math.round(H * d); }
      const k = Math.min(W / img.width, H / img.height), w = img.width * k, h = img.height * k; rect = [(W - w) / 2, (H - h) / 2, w, h]; const g = c.getContext('2d')!; g.clearRect(0, 0, c.width, c.height); g.imageSmoothingQuality = 'high'; g.drawImage(img, rect[0] * d, rect[1] * d, w * d, h * d); point();
    };
    const show = async (buf: ArrayBuffer) => {
      if (busy) { if (waiting) ack(); waiting = buf; return; } busy = true;
      try { const v = new DataView(buf); const n = await createImageBitmap(new Blob([new Uint8Array(buf, 8)], { type: 'image/jpeg' })); if (!on) return n.close(); img?.close(); img = n; crop = [0, 2, 4, 6].map(i => v.getUint16(i, true) / 65535); seen = true; setWhy(null); draw(); }
      catch { /* skip a damaged frame */ } finally { busy = false; ack(); if (waiting && on) { const n = waiting; waiting = null; show(n); } }
    };
    live.frame = show; live.cursor = p => { cur = p; point(); }; live.state = w => { if (w) { seen = false; setWhy(w); point(); } };
    call('screen.start', view()).catch(e => on && setWhy(e.message));
    const ro = new ResizeObserver(() => { draw(); call('screen.view', view()).catch(() => {}); }); ro.observe(box.current!);
    return () => { on = false; ro.disconnect(); live.frame = live.cursor = live.state = null; img?.close(); call('screen.stop').catch(() => {}); };
  }, [ready]);
  useEffect(() => { if (ready) call('screen.view', view()).catch(() => {}); }, [monitor, zoom]);
  return <div ref={box} className="live"><canvas ref={cv} role="img" aria-label="Live view of your PC screen" style={{ opacity: why ? .15 : 1 }} /><div ref={arrow} className="arrow" aria-hidden><svg width="22" height="28" viewBox="0 0 22 28"><path d="M2 2v19.5l5-4.6 3.4 8 3.7-1.6-3.4-7.8h7z" fill="#fff" stroke="#3b0d73" strokeWidth="1.8" strokeLinejoin="round" /></svg></div>{why && <p role="status">{why}</p>}</div>;
}
