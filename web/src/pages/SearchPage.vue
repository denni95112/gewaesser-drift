<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, shallowRef, useTemplateRef } from 'vue';
import { get, post, remove, type Drawing, type Drone, type Options, type Point, type Search } from '../api';
import DrawCard from '../components/DrawCard.vue';
import MeasureCard from '../components/MeasureCard.vue';
import SearchForm from '../components/SearchForm.vue';
import SearchMap from '../components/SearchMap.vue';
import { clock, message, moment } from '../text';

const options = ref<Options | null>(null);
const search = shallowRef<Search | null>(null);
/** The search as it was when the form was opened. Whoever changed it in the meantime wins */
const opened = shallowRef<Search | null>(null);
const drones = shallowRef<Drone[]>([]);
const droneProblem = ref<string | null>(null);
const problem = ref('');
const news = ref('');
const loaded = ref(false);
const editing = ref(false);
const choosing = ref<'' | 'seen' | 'pilot'>('');
const place = ref<Point | null>(null);
const pilot = ref<Point | null>(null);
const radius = ref(50);
const accuracy = ref(0);
const tapHint = ref('');
const ending = ref(false);
const canReopen = ref(false);
const copied = ref(false);
/** Clock of the server minus the one of this device, seconds */
const offset = ref(0);
const lastAnswer = ref(Date.now());
const time = ref(Date.now());
const side = useTemplateRef<HTMLElement>('side');
const mapBox = useTemplateRef<HTMLElement>('mapBox');
let timer = 0;

const isForm = computed(() => editing.value || (loaded.value && !search.value));
const hasArea = computed(() => search.value?.kind === 'canal' || search.value?.kind === 'river');
/** Without an answer of the server the area gets old and nobody would notice */
const silence = computed(() => (time.value - lastAnswer.value) / 1000);
const isOver = computed(() => silence.value > 20 && search.value !== null);
const isWrongClock = computed(() => Math.abs(offset.value) > 120);
const what = computed(() => options.value?.objects.find(item => item.id === search.value?.input.what)?.name ?? '');
const seenText = computed(() => {
    const input = search.value?.input;
    if (!input) return '';
    return input.latest - input.earliest < 60 ? moment(input.latest) : `zwischen ${moment(input.earliest)} und ${moment(input.latest)}`;
});
/** The line only ends at a lock where one is shown */
const restText = computed(() => (search.value?.ends.length ? 'weiter bis zur nächsten Schleuse' : 'weiterer Verlauf'));

const drawing = ref<Drawing | null>(null);

function take(now: Search | null) {
    const before = search.value;
    search.value = now;
    loaded.value = true;
    if (now) offset.value = now.now - Date.now() / 1000;
    if (before && !now) {
        // Ended here or on another device: nothing of it may slip into the next search
        [place.value, pilot.value, editing.value, ending.value, opened.value] = [null, null, false, false, null];
        [news.value, canReopen.value] = ['Die Suche wurde beendet.', true];
        choosing.value = 'seen';
        return;
    }
    if (now) canReopen.value = false;
    if (now && !before && !editing.value) news.value = '';
    if (!now && !editing.value && !place.value && choosing.value === '') choosing.value = 'seen';
    if (now && editing.value && opened.value && (now.id !== opened.value.id || now.version !== opened.value.version)) {
        editing.value = false;
        news.value = 'Jemand hat die Angaben inzwischen auf einem anderen Gerät geändert. Prüfe sie und trage deine Änderung noch einmal ein.';
    }
    if (now && !editing.value) {
        choosing.value = '';
        place.value = now.input.place;
        pilot.value = now.input.pilot;
        radius.value = now.input.radius;
    }
}
async function load() {
    try {
        const now = await get<Search | null>('/search');
        lastAnswer.value = Date.now();
        problem.value = '';
        take(now);
        // An old area can still stand in UAV-BOS when the search is over
        drawing.value = now ? now.drawing : await get<Drawing | null>('/drawing');
        if (now) {
            const answer = await get<{ list: Drone[]; problem: string | null }>('/drones');
            drones.value = answer.list;
            droneProblem.value = answer.problem;
        }
    } catch (error) {
        problem.value = message(error);
    }
}
async function tick() {
    time.value = Date.now();
    await load();
    timer = window.setTimeout(tick, search.value?.measuring ? 2000 : 4000);
}
// Runs on while an answer is missing
const seconds = window.setInterval(() => { time.value = Date.now(); }, 1000);
onMounted(async () => {
    while (!options.value) {
        try {
            const answer = await get<Options>('/options');
            offset.value = answer.now - Date.now() / 1000;
            options.value = answer;
        } catch (error) {
            problem.value = message(error);
            await new Promise(done => setTimeout(done, 3000));
        }
    }
    void tick();
});
onBeforeUnmount(() => {
    clearTimeout(timer);
    clearInterval(seconds);
});

/** On a phone the page scrolls, on a wide screen only the column on the left */
const isNarrow = () => window.matchMedia('(max-width: 860px)').matches;
async function show(target: 'map' | 'side') {
    await nextTick();
    if (isNarrow()) (target === 'map' ? mapBox.value : side.value)?.scrollIntoView({ block: 'start', behavior: 'smooth' });
    else side.value?.scrollTo({ top: 0 });
}

function choose(point: Point, metres = 0) {
    tapHint.value = '';
    if (choosing.value === 'pilot') {
        pilot.value = point;
        choosing.value = '';
        void show('side');
        return;
    }
    // Every further tap corrects the place, as long as the form is open
    const isFirst = place.value === null;
    place.value = point;
    accuracy.value = metres;
    choosing.value = '';
    if (isFirst) void show('side');
}
function zoomed() {
    tapHint.value = 'Näher herangeholt. Tippe die Stelle jetzt genau an.';
}
function start(what: '' | 'seen' | 'pilot') {
    [choosing.value, tapHint.value] = [what, ''];
    if (what) void show('map');
}
function edit(what: '' | 'seen' | 'pilot' = '') {
    [opened.value, editing.value, news.value] = [search.value, true, ''];
    if (what) start(what);
    else void show('side');
}
async function saved() {
    // First the new result, then the form goes: never the old area in between
    news.value = '';
    editing.value = true;
    opened.value = null;
    await load();
    editing.value = false;
    await nextTick();
    void show('map');
    await load();
}
async function conflict(text: string) {
    [editing.value, opened.value] = [false, null];
    await load();
    news.value = text;
}
function cancel() {
    [editing.value, opened.value, choosing.value] = [false, null, ''];
    void load();
}
function askEnd() {
    ending.value = true;
}
async function end() {
    try {
        await remove('/search');
        await load();
    } catch (error) {
        problem.value = message(error);
    }
}
async function reopen() {
    try {
        await post('/search/reopen');
        [news.value, canReopen.value] = ['', false];
    } catch (error) {
        [news.value, canReopen.value] = [message(error), false];
    }
    await load();
}
async function copy() {
    const text = search.value?.handover ?? '';
    try {
        await navigator.clipboard.writeText(text);
    } catch {
        // Only allowed with https: select it, then it can be copied by hand
        document.querySelector<HTMLTextAreaElement>('.handover')?.select();
        document.execCommand('copy');
    }
    copied.value = true;
    setTimeout(() => { copied.value = false; }, 3000);
}
</script>

<template>
    <main class="live-page">
        <div v-if="isOver || problem || news || isWrongClock || drawing?.failed" class="notices">
            <p v-if="isOver" class="note note-stop" role="alert">Keine Verbindung zum Server seit {{ clock(lastAnswer / 1000) }} Uhr. Das Gebiet ist von da, es wandert weiter.</p>
            <p v-else-if="problem" class="note note-stop" role="alert">{{ problem }}</p>
            <p v-if="isWrongClock" class="note note-air">Die Uhren dieses Geräts und des Servers gehen um {{ Math.round(Math.abs(offset) / 60) }} Minuten verschieden. Prüfe beide, jede Minute zählt.</p>
            <p v-if="drawing?.failed" class="note note-stop" role="alert"><strong>UAV-BOS{{ drawing.name ? `, ${drawing.name}` : '' }}:</strong> {{ drawing.text }}</p>
            <p v-if="news" class="note note-air" role="status">{{ news }} <button v-if="canReopen" type="button" class="link" @click="reopen">Wieder öffnen</button></p>
        </div>
        <div class="live-stage">
            <div ref="side" class="live-side">
                <SearchForm v-if="options && isForm" :key="editing ? `edit ${opened?.id}` : 'new'" :options="options" :place="place" :pilot="pilot" :input="editing ? opened?.input ?? null : null" :open="editing ? opened : null"
                    :choosing="choosing" :offset="offset" :accuracy="accuracy" :hint="tapHint"
                    @saved="saved" @conflict="conflict" @place="choose" @choose="start" @radius="radius = $event" @clear-pilot="pilot = null">
                    <button v-if="editing" type="button" class="btn" @click="cancel">Abbrechen</button>
                </SearchForm>
                <template v-else-if="search">
                    <p v-for="warning in search.report.warnings" :key="warning" class="note note-air">{{ warning }}</p>
                    <section class="card pad stack result" aria-live="polite">
                        <div>
                            <h1>{{ search.report.title }}</h1>
                            <p class="value">{{ search.report.value }}</p>
                        </div>
                        <p v-if="hasArea && isOver" class="update old"><strong>Stand {{ clock(search.calculatedAt) }} Uhr, veraltet.</strong> Ohne Verbindung kommt kein neues Gebiet.</p>
                        <p v-else-if="hasArea" class="update"><strong>Stand {{ clock(search.calculatedAt) }} Uhr.</strong> Aktualisiert sich um {{ clock(search.nextAt) }} Uhr.</p>
                        <ul><li v-for="line in [...search.report.details, ...search.report.hints]" :key="line">{{ line }}</li></ul>
                        <p class="hint">{{ what }}, zuletzt gesehen {{ seenText }}.</p>
                        <details v-if="search.report.basis.length">
                            <summary>So ist gerechnet</summary>
                            <ul><li v-for="line in search.report.basis" :key="line">{{ line }}</li></ul>
                        </details>
                        <div class="actions">
                            <button v-if="search.kind === 'none'" type="button" class="btn btn-primary" @click="edit('seen')">Stelle neu antippen</button>
                            <button type="button" class="btn" @click="edit()">Angaben ändern</button>
                            <button v-if="hasArea && !search.input.pilot" type="button" class="btn" @click="edit('pilot')">Startplatz setzen</button>
                        </div>
                    </section>
                    <MeasureCard v-if="hasArea" :search="search" :drones="drones" :drone-problem="droneProblem" @changed="load" />
                    <DrawCard v-if="hasArea || search.drawing" :search="search" @changed="load" />
                    <details v-if="search.handover" class="card change">
                        <summary>Text für die Leitstelle</summary>
                        <div class="pad stack">
                            <textarea class="handover" readonly :value="search.handover" aria-label="Text für die Leitstelle"></textarea>
                            <div><button type="button" class="btn" @click="copy">{{ copied ? 'Kopiert' : 'Kopieren' }}</button></div>
                        </div>
                    </details>
                    <div class="actions">
                        <button v-if="!ending" type="button" class="btn btn-danger" @click="askEnd">Suche beenden</button>
                        <template v-else>
                            <button type="button" class="btn" @click="ending = false">Weitersuchen</button>
                            <button type="button" class="btn btn-danger" @click="end">Für alle beenden</button>
                        </template>
                    </div>
                </template>
                <p v-else class="card pad hint">Wird geladen…</p>
                <p class="hint">Erprobung. Nur eine erste Einschätzung, kein amtliches Suchgebiet. Das Gebiet von Leitstelle oder Seenotleitung gilt immer vor diesem.</p>
            </div>
            <div ref="mapBox" class="stack map-side">
                <SearchMap :search="isForm ? null : search" :seen="place" :radius="radius" :pilot="pilot" :drones="drones" :choosing="choosing !== '' || isForm" :close="choosing === 'pilot' ? 13 : 15" @place="choose" @zoomed="zoomed" />
                <ul v-if="search && hasArea && !isForm" class="legend">
                    <li><i></i>zuerst absuchen</li><li><i class="key-then"></i>danach</li><li v-if="search.banks.length"><i class="key-bank"></i>Ufer, zu dem der Wind drückt</li><li v-if="search.kind === 'canal'"><i class="key-rest"></i>{{ restText }}</li>
                </ul>
            </div>
        </div>
    </main>
</template>
