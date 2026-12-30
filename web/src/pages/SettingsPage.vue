<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue';
import { useRouter } from 'vue-router';
import { get, post, put, type Settings } from '../api';
import SiteFooter from '../components/SiteFooter.vue';
import UpdateCard from '../components/UpdateCard.vue';
import { session } from '../session';
import { message } from '../text';

const router = useRouter();
const settings = ref<Settings | null>(null);
const problem = ref('');
const flight = reactive({ floor: 25, returnHeight: 100, minHeadwind: 7, coldFloor: true, maxDistance: '' as number | '' });
const unit = reactive({ unitName: '', leitstelle: '' });
const uavBos = reactive({ url: '', key: '' });
const password = reactive({ old: '', next: '' });
type Status = { text: string; ok: boolean } | null;
const status = reactive<Record<'flight' | 'unit' | 'uavBos' | 'password', Status>>({ flight: null, unit: null, uavBos: null, password: null });

async function load() {
    try {
        const now = await get<Settings>('/settings');
        settings.value = now;
        Object.assign(flight, now.flight, { maxDistance: now.maxDistance ?? '' });
        Object.assign(unit, { unitName: now.unitName, leitstelle: now.leitstelle });
        uavBos.url = now.uavBosUrl;
    } catch (error) {
        problem.value = message(error);
    }
}
onMounted(load);

async function save(part: keyof typeof status, run: () => Promise<Status>) {
    status[part] = { text: 'Wird gespeichert…', ok: true };
    try {
        status[part] = await run();
    } catch (error) {
        status[part] = { text: message(error), ok: false };
    }
}
const saveFlight = () => save('flight', async () => { await put('/settings', { ...flight, maxDistance: flight.maxDistance === '' ? 0 : flight.maxDistance }); return { text: 'Gespeichert.', ok: true }; });
const saveUnit = () => save('unit', async () => { await put('/settings', { ...unit }); return { text: 'Gespeichert.', ok: true }; });
const saveUavBos = () => save('uavBos', async () => {
    await put('/connection', { uavBosUrl: uavBos.url, uavBosKey: uavBos.key });
    uavBos.key = '';
    if (settings.value) settings.value.hasUavBosKey = true;
    return post<{ text: string; ok: boolean }>('/connection/test');
});
const savePassword = () => save('password', async () => {
    await put('/password', { old: password.old, password: password.next });
    Object.assign(password, { old: '', next: '' });
    return { text: 'Das neue Passwort gilt ab jetzt auf allen Geräten.', ok: true };
});
async function logout() {
    await post('/logout').catch(() => {});
    session.loggedIn = false;
    await router.push('/anmelden');
}
</script>

<template>
    <main class="page settings">
        <h1>Einstellungen</h1>
        <UpdateCard />
        <p v-if="problem" class="note note-stop" role="alert">{{ problem }}</p>
        <template v-if="settings">
            <form class="card pad stack" @submit.prevent="saveFlight">
                <h2>Drohne</h2>
                <p class="sub">Daraus rechnet das Programm, wie weit ihr von einem Startplatz aus suchen könnt. Nimm dieselben Werte wie in der Flugzeit-Kalkulation.</p>
                <div class="cols">
                    <div class="field"><label for="maxDistance">Höchste Entfernung vom Piloten, m</label><input id="maxDistance" v-model.number="flight.maxDistance" type="number" min="100" max="20000" step="100" placeholder="keine, nur der Akku zählt"></div>
                    <div class="field"><label for="floor">Mindestakku bei der Landung, %</label><input id="floor" v-model.number="flight.floor" type="number" min="20" max="60" required></div>
                    <div class="field"><label for="returnHeight">Rückkehrhöhe laut DJI Pilot, m</label><input id="returnHeight" v-model.number="flight.returnHeight" type="number" min="20" max="500" required></div>
                    <div class="field"><label for="minHeadwind">Mindestens angenommener Gegenwind, m/s</label><input id="minHeadwind" v-model.number="flight.minHeadwind" type="number" min="5" max="15" step="0.5" required></div>
                </div>
                <label class="check"><input v-model="flight.coldFloor" type="checkbox"> Bei Kälte mehr Mindestakku</label>
                <div><button type="submit" class="btn btn-primary">Speichern</button></div>
                <p v-if="status.flight" :class="status.flight.ok ? 'hint' : 'note note-stop'" role="status">{{ status.flight.text }}</p>
            </form>
            <form class="card pad stack" @submit.prevent="saveUnit">
                <h2>Einheit und Leitstelle</h2>
                <p class="sub">Steht im Text für die Leitstelle und auf allen Tidegewässern ganz oben.</p>
                <div class="cols">
                    <div class="field"><label for="unitName">Name eurer Einheit</label><input id="unitName" v-model="unit.unitName" type="text" maxlength="80"></div>
                    <div class="field"><label for="leitstelle">Leitstelle, Name und Nummer</label><input id="leitstelle" v-model="unit.leitstelle" type="text" maxlength="80"></div>
                </div>
                <div><button type="submit" class="btn btn-primary">Speichern</button></div>
                <p v-if="status.unit" :class="status.unit.ok ? 'hint' : 'note note-stop'" role="status">{{ status.unit.text }}</p>
            </form>
            <form v-if="!session.demo" class="card pad stack" @submit.prevent="saveUavBos">
                <h2>UAV-BOS</h2>
                <p class="sub">Von hier kommt die Position der Drohne für die Driftmessung. Der Key braucht devices:read und telemetry:read. Um das Suchgebiet in eine Mission zu zeichnen, zusätzlich missions:read und map_elements:write.</p>
                <div class="field"><label for="uavbos-url">Adresse der API</label><input id="uavbos-url" v-model="uavBos.url" type="text" placeholder="https://customer-api.uav-bos.de" autocomplete="off"></div>
                <div class="field"><label for="uavbos-key">API-Key</label><input id="uavbos-key" v-model="uavBos.key" type="password" autocomplete="off" :placeholder="settings.hasUavBosKey ? 'eingetragen' : ''"></div>
                <div><button type="submit" class="btn btn-primary">Speichern und prüfen</button></div>
                <p v-if="status.uavBos" :class="status.uavBos.ok ? 'hint' : 'note note-stop'" role="status">{{ status.uavBos.text }}</p>
            </form>
            <form v-if="!session.demo" class="card pad stack" @submit.prevent="savePassword">
                <h2>Passwort</h2>
                <div class="cols">
                    <div class="field"><label for="old">Bisheriges Passwort</label><input id="old" v-model="password.old" type="password" autocomplete="current-password" required></div>
                    <div class="field"><label for="next">Neues Passwort</label><input id="next" v-model="password.next" type="password" autocomplete="new-password" minlength="8" required></div>
                </div>
                <div class="actions"><button type="submit" class="btn">Ändern</button><button type="button" class="btn" @click="logout">Abmelden</button></div>
                <p v-if="status.password" :class="status.password.ok ? 'hint' : 'note note-stop'" role="status">{{ status.password.text }}</p>
            </form>
        </template>
        <p class="hint">Gewässer-Drift {{ session.version }}. Gewässer: © OpenStreetMap-Mitwirkende, ODbL. Wasserstände, Strömungsvorhersage (CC BY 4.0) und Gezeitenstromatlas (dl-de/by-2-0, verändert): Bundesamt für Seeschifffahrt und Hydrographie. Wind: Deutscher Wetterdienst über Open-Meteo.</p>
    </main>
    <SiteFooter />
</template>
