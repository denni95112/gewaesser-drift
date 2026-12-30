// Pages of the demo in a real browser: node tests/ui/ui.js (needs PLAYWRIGHT = folder of the playwright package, .NET and the built pages)
'use strict';
const { spawn } = require('node:child_process');
const { mkdtempSync, rmSync } = require('node:fs');
const { tmpdir } = require('node:os');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT || 'playwright');

const base = 'http://127.0.0.1:5096';
const wait = ms => new Promise(done => setTimeout(done, ms));
let failures = 0;
const ok = (name, good, info = '') => { if (!good) failures++; console.log(good ? 'ok  ' : 'FAIL', name, good ? '' : info); };
async function until(name, check, seconds = 20) {
    let last;
    for (let i = 0; i < seconds * 5; i++) {
        try { last = await check(); if (last === true) return ok(name, true); } catch (error) { last = error.message; }
        await wait(200);
    }
    ok(name, false, String(last).slice(0, 300));
}

(async () => {
    const data = mkdtempSync(path.join(tmpdir(), 'drift-ui-'));
    const program = path.join(__dirname, '../../src/WaterDrift.Server/bin/Debug/net10.0/Drift.dll');
    let server;
    const startServer = async () => {
        server = spawn('dotnet', [program, '--demo', `--data=${data}`, `--urls=${base}`], { stdio: 'ignore' });
        for (let i = 0; i < 60 && !(await fetch(`${base}/api/session`).catch(() => null)); i++) await wait(300);
    };
    await startServer();
    const browser = await chromium.launch();
    try {
        const context = await browser.newContext({ viewport: { width: 1400, height: 900 }, locale: 'de-DE', timezoneId: 'Europe/Berlin' });
        await context.route('https://tile.openstreetmap.org/**', route => route.fulfill({ contentType: 'image/svg+xml', body: '<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256"/>' }));
        const page = await context.newPage();
        const problems = [];
        let quiet = false;
        page.on('pageerror', error => problems.push(error.message));
        page.on('console', message => { if (message.type() === 'error' && !quiet) problems.push(message.text()); });
        const side = () => page.innerText('.live-side');

        // ---- New search ----
        await page.goto(base);
        await until('asks for the place first', async () => /Tippe die Stelle auf der Karte an/.test(await side()));
        ok('proviso is named', /kein amtliches Suchgebiet/.test(await side()));
        await page.click('text=Suchgebiet zeigen');
        await until('place is missing', async () => /Tippe zuerst auf der Karte/.test(await side()));
        await page.mouse.click(1000, 450);
        await until('first tap only brings it closer', async () => /Tippe die Stelle jetzt genau an/.test(await side()) && (await page.locator('.map-seen').count()) === 0);
        await wait(500);
        await page.mouse.dblclick(1000, 450);
        await wait(600);
        ok('double tap only zooms', (await page.locator('.map-seen').count()) === 0);
        await page.mouse.click(1000, 450);
        await until('tap sets the place', async () => (await page.locator('.map-seen').count()) === 1);
        const marker = async () => (await page.locator('.map-seen').boundingBox()).x;
        const before = await marker();
        await page.mouse.click(1080, 450);
        await until('another tap corrects it', async () => Math.abs((await marker()) - before - 80) < 5);
        await page.click('text=Suchgebiet zeigen');
        await until('time is missing', async () => /Trage ein, wann/.test(await side()));
        await page.click('text=Stelle ändern');
        await page.click('text=Beispiel nehmen');
        const began = Date.now();
        await page.click('text=Suchgebiet zeigen');
        await until('area is shown', async () => /Zuerst [\d,.]+ k?m absuchen/.test(await side()) && (await page.locator('.zone-first').count()) > 0);
        ok('quickly', Date.now() - began < 4000, Date.now() - began);
        ok('rest up to the locks', (await page.locator('.zone-rest').count()) > 0);
        ok('flight plan', /Bei Start an der letzten Stelle \(angenommen\), Matrice 30T, Akku 95 %: .* erreichbar/.test(await side()));
        ok('tells when it changes', /Stand \d\d:\d\d Uhr\. Aktualisiert sich um \d\d:\d\d Uhr/.test(await side()));
        await page.click('text=So ist gerechnet');
        ok('basis', /Wind 7 m\/s aus Südwest/.test(await side()));

        // ---- Changes ----
        await page.click('text=Angaben ändern');
        ok('form keeps the input', (await page.inputValue('#what')) === 'person');
        await page.selectOption('#what', 'board');
        ok('question only for persons', (await page.locator('text=weiß nicht').count()) === 0);
        await page.click('text=Genauer: Strömung');
        await page.selectOption('#flow', 'calm');
        await page.selectOption('select[aria-label="Wind aus"]', { label: 'aus Nord' });
        await page.click('text=Neu rechnen');
        await until('direction needs a speed', async () => /auch die Stärke/.test(await side()));
        await page.selectOption('select[aria-label="Wind aus"]', '');
        await page.click('text=Auf der Karte wählen');
        await page.mouse.click(1000, 450);
        await until('place to take off', async () => (await page.locator('.map-place').count()) === 1);
        await page.click('text=Neu rechnen');
        await until('board', async () => /Brett, Luftmatratze/.test(await side()));
        ok('own place to take off on the map', (await page.locator('.map-place').count()) >= 1);
        // Another workplace sees the same
        const second = await context.newPage();
        await second.goto(base);
        await until('second workplace', async () => /Brett, Luftmatratze/.test(await second.innerText('.live-side')));
        // It changes something while the form is open here
        await page.click('text=Angaben ändern');
        await second.click('text=Angaben ändern');
        await second.selectOption('#what', 'kayak');
        await second.click('text=Neu rechnen');
        await until('change of the other one is told', async () => /Jemand hat die Angaben inzwischen/.test(await page.innerText('main')) && /Kajak oder Kanu/.test(await side()));
        // It ends the search, and nothing of it is left
        await second.click('text=Suche beenden');
        await second.click('text=Für alle beenden');
        await until('end is told', async () => /Die Suche wurde beendet/.test(await page.innerText('main')) && /Tippe die Stelle/.test(await side()));
        ok('old place is gone', (await page.locator('.map-seen').count()) === 0);
        await page.click('text=Wieder öffnen');
        await until('opened again', async () => /Kajak oder Kanu/.test(await side()));
        await second.close();

        // ---- Measuring ----
        await page.click('text=Drift vor Ort messen');
        await until('drone is offered', async () => (await page.locator('text=Start mit Drohne 1').count()) === 1);
        await page.click('text=Start mit Drohne 1');
        await until('measures', async () => /Noch zu kurz/.test(await side()));
        ok('can not be used yet', await page.locator('text=Stopp und übernehmen').isDisabled());
        await page.click('text=Abbrechen');
        await until('cancelled', async () => (await page.locator('text=Start mit Drohne 1').count()) === 1);
        await page.click('text=Vom Ufer gemessen eintragen');
        await page.fill('input[aria-label="Meter in der Minute"]', '6');
        await page.selectOption('select[aria-label="Treibt nach"]', { label: 'Osten' });
        await page.click('button:text-is("Eintragen")');
        await until('measured from the bank', async () => /6 m in der Minute nach Osten/.test(await side()));

        // ---- Text and settings ----
        await page.click('text=Text für die Leitstelle');
        ok('text for the control centre', /Zuletzt gesehen: .*kein amtliches Suchgebiet/s.test(await page.inputValue('.handover')));
        await page.click('.app-nav a[href="/einstellungen"]');
        await page.waitForSelector('#maxDistance');
        await page.fill('#maxDistance', '300');
        await page.locator('form:has(#maxDistance) button').click();
        await until('settings are kept', async () => /Gespeichert/.test(await page.innerText('main')));
        await page.click('.app-nav a[href="/"]');
        await until('shorter range counts', async () => /Danach umsetzen|Nicht erreichbar|zu weit weg|Startplatz/.test(await side()));

        // ---- Tidal Ems ----
        await page.evaluate(async () => { const now = await fetch('/api/search').then(answer => answer.json()); await fetch('/api/search', { method: 'PUT', headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'test' }, body: JSON.stringify({ id: now.id, version: now.version, place: [53.255, 7.3947], latest: Date.now() / 1000 - 2400, what: 'person', radius: 100 }) }); });
        await until('Ems with its direction', async () => /Ebbe: Das Wasser läuft zur See|Flut: Das Wasser läuft (schwach )?flussauf|Das Wasser steht/.test(await side()) && /0421 53687-0/.test(await side()));
        ok('area on the river', (await page.locator('.zone-first').count()) > 0);

        // ---- Ems mouth: an area ----
        const put = body => page.evaluate(async body => {
            const now = await fetch('/api/search').then(answer => answer.text()).then(text => (text ? JSON.parse(text) : null));
            return (await fetch('/api/search', { method: 'PUT', headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'test' }, body: JSON.stringify({ id: now?.id, version: now?.version, latest: Date.now() / 1000 - 1800, what: 'person', radius: 100, ...body }) })).status;
        }, body);
        ok('saved', (await put({ place: [53.3288, 7.0076] })) === 200);
        await until('area in the Ems mouth', async () => /Zuerst [\d,]+ km² absuchen/.test(await side()) && (await page.locator('.area-first').count()) > 0);
        await put({ place: [53.336, 7.05], what: 'board', windSpeed: 12, windFrom: 200, latest: Date.now() / 1000 - 5400 });
        await until('shore first', async () => /Zuerst [\d,]+ k?m Ufer/.test(await side()) && (await page.locator('.zone-first').count()) > 0);
        // What is to be searched must be in the picture, also when it lies far from the last place
        await put({ place: [53.322, 7.05], what: 'board', windSpeed: 14, windFrom: 180, latest: Date.now() / 1000 - 10800 });
        await until('everything ashore', async () => /Ufer/.test(await page.innerText('h1')));
        for (const width of [1400, 820, 390]) {
            await page.setViewportSize({ width, height: 844 });
            await page.goto(base);
            await until(`${width} px: the shore is on the map`, async () => page.evaluate(() => {
                const map = document.querySelector('.map').getBoundingClientRect();
                const parts = [...document.querySelectorAll('.map .zone-first, .map .zone-then, .map .area-first')].map(part => part.getBoundingClientRect());
                return parts.length > 0 && parts.every(box => box.width + box.height > 0 && box.left >= map.left - 1 && box.right <= map.right + 1 && box.top >= map.top - 1 && box.bottom <= map.bottom + 1);
            }));
        }
        await page.setViewportSize({ width: 1400, height: 900 });
        await page.goto(base);
        await until('nothing to enter from the bank on tidal water', async () => (await page.locator('text=Vom Ufer gemessen eintragen').count()) === 0 && (await page.locator('text=Mitten im Strom messen').count()) === 1);
        await put({ place: [53.72, 7.1] });
        await until('sea', async () => /0421 53687-0/.test(await side()) && (await page.locator('.handover').count()) === 1);
        await put({ place: [53.4, 7.05] });
        await until('land', async () => /Hier ist kein bekannter Kanal/.test(await side()));
        await page.click('text=Stelle neu antippen');
        await until('a tap counts at once', async () => /Tippe die Stelle/.test(await side()));
        await page.click('text=Abbrechen');
        await put({ place: [53.255, 7.3947] });

        // ---- Drawing into UAV-BOS (in the demo nothing leaves the computer) ----
        await page.click('text=In UAV-BOS zeichnen');
        await until('mission is offered', async () => (await page.locator('#mission option').count()) === 2);
        await page.locator('button:text-is("Zeichnen")').click();
        await until('drawn with its time', async () => /Gezeichnet, Stand \d\d:\d\d Uhr\. Wird um \d\d:\d\d Uhr erneuert/.test(await side()));
        await page.click('text=Nicht mehr zeichnen');
        await until('not any more', async () => (await page.locator('summary:text-is("In UAV-BOS zeichnen")').count()) === 1);
        await until('another mission can be chosen at once', async () => (await page.locator('#mission option').count()) === 2);

        // ---- The map stays where somebody has zoomed to ----
        const scale = () => page.innerText('.leaflet-control-scale-line');
        const wide = await scale();
        for (let i = 0; i < 3; i++) { await page.click('.leaflet-control-zoom-in'); await wait(400); }
        const near = await scale();
        await wait(9000);
        ok('zoom stays', near !== wide && (await scale()) === near, `${wide} ${near} ${await scale()}`);
        await page.click('text=Alles zeigen');

        // ---- Every size ----
        for (const width of [360, 390, 820, 1280]) {
            await page.setViewportSize({ width, height: 800 });
            await wait(400);
            for (const address of ['/', '/einstellungen', '/ueber', '/changelog']) {
                await page.goto(base + address);
                await wait(900);
                const over = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
                ok(`${width} px: ${address}`, over <= 0, over);
            }
        }
        await page.setViewportSize({ width: 390, height: 844 });
        await page.goto(base);
        await until('map comes first on a phone', async () => (await page.locator('.map').boundingBox()).y < 330);
        await page.click('text=Angaben ändern');
        await page.click('text=Stelle ändern');
        await until('the map is in sight for the tap', async () => { const box = await page.locator('.map').boundingBox(); return box.y > -20 && box.y < 400; });
        await page.click('text=Abbrechen');
        await page.setViewportSize({ width: 1400, height: 900 });

        // ---- Without the server ----
        quiet = true;
        server.kill('SIGKILL');
        await until('no connection is told', async () => /Keine Verbindung zum Server/.test(await page.innerText('main')), 10);
        await until('the area is old', async () => /es wandert weiter/.test(await page.innerText('main')) && /veraltet/.test(await side()), 40);
        await startServer();
        await until('goes on by itself', async () => !/Keine Verbindung/.test(await page.innerText('main')) && /absuchen/.test(await side()), 20);
        quiet = false;
        // What UAV-BOS says must be seen without opening anything, also after the end of the search
        await page.route('**/api/drawing', route => route.fulfill({ json: { mission: '', name: '', text: 'Ein altes Suchgebiet steht noch in UAV-BOS.', failed: true } }));
        await page.dblclick('text=Suche beenden');
        await wait(500);
        ok('double tap does not end it', /Suche beenden/.test(await side()));
        await page.click('text=Suche beenden');
        await page.click('text=Für alle beenden');
        await until('ended', async () => /Neue Suche/.test(await side()));
        await until('old area in UAV-BOS is told', async () => /UAV-BOS: Ein altes Suchgebiet steht noch/.test(await page.innerText('.notices')));
        ok('no errors in the pages', problems.length === 0, problems.join(' | '));
    } finally {
        await browser.close();
        server.kill('SIGKILL');
        rmSync(data, { recursive: true, force: true });
    }
    console.log('failures', failures);
    process.exit(failures ? 1 : 0);
})().catch(error => { console.error('ABORT', error); process.exit(1); });
