# Drives the real interface (phone + PC window) against the real app. usage: e2e.py <admin token> <base url> <shots dir>
import sys, re, time, json
from playwright.sync_api import sync_playwright
tok, base, out = sys.argv[1:4]; res = []
def t(name, f):
    try: f(); res.append(1); print('PASS', name)
    except Exception as e: res.append(0); print('FAIL', name, '-', str(e).split('\n')[0][:260])
with sync_playwright() as p:
    b = p.chromium.launch(executable_path='/opt/pw-browsers/chromium', args=['--host-resolver-rules=MAP vm.local 127.0.0.1','--no-proxy-server'])
    pc = b.new_page(viewport={'width': 1120, 'height': 780}); errs = []; pc.on('pageerror', lambda e: errs.append('pc ' + str(e))); pc.on('console', lambda m: m.type == 'error' and errs.append('pc ' + m.text))
    pc.goto('http://127.0.0.1:47802/desktop#k=' + tok); pc.wait_for_selector('.codebig')
    def getcode(): pc.wait_for_function("/[A-Z0-9]{4} [A-Z0-9]{4}/.test(document.querySelector('.codebig')?.textContent)"); return pc.inner_text('.codebig').replace(' ', '')
    code = getcode(); time.sleep(.4); pc.screenshot(path=out + '/pc-pair.png')
    c = b.new_context(viewport={'width': 390, 'height': 844}, device_scale_factor=2, has_touch=True, is_mobile=True, ignore_https_errors=True, user_agent='Mozilla/5.0 (Linux; Android) TestPhone'); m = c.new_page(); m.on('pageerror', lambda e: errs.append('phone ' + str(e))); m.on('console', lambda x: x.type == 'error' and 'WebSocket' not in x.text and 'fetching the script' not in x.text and errs.append('phone ' + x.text))
    m.goto(base + '/#c=' + code); m.wait_for_selector('.code')
    def pairing():
        assert m.input_value('.code') == code; m.screenshot(path=out + '/phone-pair.png'); m.click('button:has-text("Pair")'); m.wait_for_selector('.grid', timeout=8000)
    t('Phone pairs with the code from the QR link', pairing)
    if not res[-1]: print(m.inner_text('body')); print(errs); sys.exit(1)
    time.sleep(2.6); m.screenshot(path=out + '/deck-gaming.png')
    tab = lambda n: (m.click(f'.tabs button:has-text("{n}")'), time.sleep(.7))
    def reload(): m.reload(); m.wait_for_selector('.grid', timeout=8000)
    t('Phone reconnects on its own after reopening', reload)
    if '--tls' in sys.argv:
        def revoke(): pc.click('nav button:has-text("Phones")'); pc.click('button:has-text("Revoke")'); pc.click('text=Click again to revoke'); m.wait_for_selector('text=removed from your PC', timeout=5000)
        t('Revoking on the PC logs the phone out', revoke); t('No page errors', lambda: (_ for _ in ()).throw(Exception(str(errs))) if errs else None); print(sum(res), 'passed', len(res) - sum(res), 'failed'); sys.exit(len(res) != sum(res))
    def prof(): m.click('.pills button:has-text("Productivity")'); m.wait_for_selector('text=Snap left'); time.sleep(.5); m.screenshot(path=out + '/deck-work.png'); m.click('.pills button:has-text("Entertainment")'); time.sleep(.6); m.screenshot(path=out + '/deck-media.png'); m.click('.pills button:has-text("Gaming")'); time.sleep(.5)
    t('Switching profiles', prof)
    def drag():
        m.click('text=Edit layout'); time.sleep(.4); order = lambda: m.eval_on_selector_all('[data-tile]', 'e=>e.map(x=>x.innerText.split("\\n")[0].trim())'); a = order(); s = m.locator('[data-tile]:has-text("Screenshot")').bounding_box(); d = m.locator('[data-tile]:has-text("Record")').bounding_box()
        cdp = c.new_cdp_session(m); P = lambda k, x, y: cdp.send('Input.dispatchTouchEvent', {'type': k, 'touchPoints': [{'x': x, 'y': y}] if k != 'touchEnd' else []})
        x, y = s['x'] + 30, s['y'] + 30; P('touchStart', x, y); time.sleep(.35)
        for i in range(1, 13): P('touchMove', x + (d['x'] - s['x']) * i / 12, y + (d['y'] - s['y']) * i / 12); time.sleep(.03)
        m.screenshot(path=out + '/deck-drag.png'); time.sleep(.3); P('touchEnd', 0, 0); time.sleep(.4); n = order(); assert n != a, 'order unchanged'; assert n.index('Record') < n.index('Screenshot'), n
    t('Drag and drop reorders by touch', drag)
    def editor():
        m.locator('[data-tile]:has-text("Game Bar")').tap(); m.wait_for_selector('.sheet'); time.sleep(.5); m.fill('.sheet input >> nth=0', 'Overlay'); m.click('.seg button:has-text("Wide")'); m.click('button[aria-label="mint"]'); m.click('button[aria-label="Flame"]'); m.screenshot(path=out + '/editor.png'); m.click('.sheet >> text=Done'); time.sleep(.5); assert m.locator('[data-tile]:has-text("Overlay")').bounding_box()['width'] > 150
    t('Changing size, colour, icon and label', editor)
    def addapp(): m.click('text=Add button'); time.sleep(.4); m.screenshot(path=out + '/add.png'); m.click('.list button:has-text("Game or app")'); m.click('.appcard:has-text("Hades II")'); time.sleep(.6); assert m.locator('[data-tile]:has-text("Hades II")').count() == 1
    t('Adding a game button', addapp)
    def macro():
        m.click('text=Add button'); time.sleep(.4); m.click('.list button:has-text("Macro")'); time.sleep(.5); m.click('.sheet button:has-text("+ Keys")'); m.click('.keyp button:text-is("Ctrl")'); m.click('.keyp button:text-is("S")'); m.click('.sheet button:has-text("+ Wait")'); m.click('.sheet button:has-text("+ Text")'); m.fill('input[aria-label="Text to type"]', 'gg'); m.screenshot(path=out + '/macro.png'); m.click('.sheet >> text=Done'); time.sleep(.4)
    t('Building a macro', macro)
    def save(): m.click('.editbar >> text=Save'); m.wait_for_selector('text=Edit layout'); m.reload(); m.wait_for_selector('text=Overlay', timeout=8000); time.sleep(2.2); m.screenshot(path=out + '/deck-custom.png')
    t('Layout is saved on the PC and survives a restart', save)
    def rec(): return open('/tmp/wp/drive_c/rec.txt').read()
    def runmacro(): n = len(rec()); m.locator('.key:has-text("Macro")').tap(); time.sleep(1.8); r = rec()[n:]; assert 'DOWN 11' in r and 'DOWN 53' in r and r.count('CHAR 67') == 2, r
    t('Tapping the macro button runs it on the PC', runmacro)
    def mute(): m.locator('.key:has-text("Mic")').first.tap(); m.wait_for_selector('.key.muted', timeout=5000); m.locator('.key.muted').tap(); time.sleep(1.8); assert not m.locator('.key.muted').count()
    t('Mic mute button shows live state', mute)
    def audio(): tab('Audio'); m.wait_for_selector('.mix:has-text("tone")'); s = m.locator('.slider[aria-label="tone"]'); bb = s.bounding_box(); m.touchscreen.tap(bb['x'] + bb['width'] * .25, bb['y'] + 20); time.sleep(2.8); v = int(s.get_attribute('aria-valuenow')); assert 20 <= v <= 30, v; m.screenshot(path=out + '/audio.png')
    t('App volume slider changes the PC and stays put', audio)
    def apps(): tab('Apps'); m.wait_for_selector('.appcard img'); time.sleep(1); m.screenshot(path=out + '/apps.png'); m.fill('input[type=search]', 'alan'); time.sleep(.3); assert m.locator('.appcard').count() == 1
    t('Game list with artwork and search', apps)
    def pcpage(): tab('PC'); m.wait_for_selector('text=AMD Radeon RX 9070 XT'); time.sleep(5); m.screenshot(path=out + '/pc.png'); m.evaluate("document.querySelector('.scroll').scrollTop=9999"); time.sleep(.5); m.screenshot(path=out + '/pc2.png')
    t('PC readings and displays', pcpage)
    def remote():
        tab('Remote'); bb = m.locator('.pad').bounding_box(); n = len(rec()); cx, cy = bb['x'] + 100, bb['y'] + 100; m.touchscreen.tap(cx, cy); time.sleep(.6); assert 'LDOWN' in rec()[n:], 'no click'; cdp = c.new_cdp_session(m); n = len(rec())
        T = lambda k, pts: cdp.send('Input.dispatchTouchEvent', {'type': k, 'touchPoints': [{'x': x, 'y': y, 'id': i} for i, (x, y) in enumerate(pts)]}); T('touchStart', [(cx, cy)])
        for i in range(8): T('touchMove', [(cx + i * 6, cy + i * 3)]); time.sleep(.02)
        T('touchEnd', []); time.sleep(.4); assert 'MOVE' in rec()[n:] and 'LDOWN' not in rec()[n:], 'move'; n = len(rec()); time.sleep(.3); T('touchStart', [(cx, cy)]); T('touchStart', [(cx, cy), (cx + 60, cy)]); T('touchEnd', []); time.sleep(.5); assert 'RDOWN' in rec()[n:], 'two-finger tap ' + rec()[n:]
        T('touchStart', [(cx, cy)]); T('touchStart', [(cx, cy), (cx + 60, cy)]); n = len(rec())
        for i in range(8): T('touchMove', [(cx, cy - i * 9), (cx + 60, cy - i * 9)]); time.sleep(.02)
        T('touchEnd', []); time.sleep(.4); assert 'WHEEL -' in rec()[n:], 'scroll ' + rec()[n:]; m.screenshot(path=out + '/remote.png')
    t('Trackpad: click, move, right-click, scroll', remote)
    def liveview():
        m.wait_for_function("document.querySelector('.live canvas')?.style.opacity==='1'"); px = "(()=>{const c=document.querySelector('.live canvas'),g=c.getContext('2d'),d=g.getImageData(c.width>>1,c.height>>1,1,1).data;return [...d]})()"; v = m.evaluate(px); assert v[3] == 255 and max(v[:3]) > 40, v; assert m.evaluate("document.querySelector('.arrow').style.opacity") == '1'; m.screenshot(path=out + '/live1.png')
        m.click('button[aria-label^="Zoom"]'); time.sleep(1); m.screenshot(path=out + '/live2.png'); m.click('button:has-text("Full")'); time.sleep(1.2); m.screenshot(path=out + '/live-full.png'); n = len(rec()); cdp = c.new_cdp_session(m); T = lambda k, q: cdp.send('Input.dispatchTouchEvent', {'type': k, 'touchPoints': [{'x': x, 'y': y} for x, y in q]}); a = m.evaluate("getComputedStyle(document.querySelector('.arrow')).transform"); T('touchStart', [(200, 300)])
        for i in range(8): T('touchMove', [(200, 300 - i * 7)]); time.sleep(.02)
        T('touchEnd', []); time.sleep(.6); mv = [list(map(int, l.split()[1:])) for l in rec()[n:].splitlines() if l.startswith('MOVE')]; assert mv and mv[-1][0] < mv[0][0] and abs(mv[-1][1] - mv[0][1]) < 6, mv; m.click('[aria-label="Close full screen"]'); m.click('.view button:has-text("Screen")'); time.sleep(.3); assert not m.locator('.live').count(); m.click('.view button:has-text("Screen")'); m.wait_for_selector('.live')
    t('Live view: picture, pointer, zoom, sideways full screen, off switch', liveview)
    def kb(): n = len(rec()); m.click('button:has-text("Keyboard")'); m.keyboard.type('hi'); m.keyboard.press('Backspace'); m.click('.keys button:text-is("Ctrl")'); time.sleep(.2); m.keyboard.type('a'); time.sleep(.7); r = rec()[n:]; assert 'CHAR 68' in r and 'CHAR 69' in r and 'DOWN 8' in r and re.search(r'DOWN 11\s+DOWN 41', r), r
    t('Keyboard: typing, backspace, Ctrl+A', kb)
    def pcwin():
        for i, n in enumerate(['Phones', 'Game Guard', 'Settings']): pc.click(f'nav button:has-text("{n}")'); time.sleep(.5); pc.screenshot(path=f'{out}/pc-{i}.png')
        pc.click('nav button:has-text("Phones")'); pc.click('button[aria-label="Mouse, keyboard and macros"]'); m.wait_for_selector('text=turned off for this phone', timeout=4000); pc.click('button[aria-label="Mouse, keyboard and macros"]')
    t('PC window: permissions apply to the phone at once', pcwin)
    def guard():
        import subprocess, os, shutil; shutil.copy('/tmp/fx/idle.exe', '/tmp/fx/cs2.exe'); env = dict(os.environ, WINEPREFIX='/tmp/wp', WINEDEBUG='-all'); g = subprocess.Popen(['wine', '/tmp/fx/cs2.exe'], env=env); tab('Deck'); m.wait_for_selector('text=Game Guard is on', timeout=9000); time.sleep(.6); m.screenshot(path=out + '/guard.png'); n = len(rec()); m.locator('.key:has-text("Macro")').tap(force=True); time.sleep(1); assert rec()[n:] == ''; subprocess.run(['wine', 'taskkill', '/f', '/im', 'cs2.exe'], env=env, capture_output=True); m.wait_for_selector('text=Game Guard is on', state='detached', timeout=9000)
    t('Game Guard banner appears, pauses input, then clears', guard)
    t('No page errors', lambda: (_ for _ in ()).throw(Exception(str(errs))) if errs else None)
    b.close()
print(sum(res), 'passed,', len(res) - sum(res), 'failed'); sys.exit(len(res) != sum(res))
