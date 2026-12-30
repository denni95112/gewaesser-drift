<script setup lang="ts">
import { computed, reactive, ref, watch } from 'vue';
import { Conflict, put, type Options, type Point, type SearchInput } from '../api';
import { session } from '../session';
import { message, moment } from '../text';

/** What the crew knows. Three questions, everything else can stay as it is */
const props = defineProps<{ options: Options; place: Point | null; pilot: Point | null; input: SearchInput | null; open: { id: number; version: number } | null; choosing: '' | 'seen' | 'pilot'; offset: number; accuracy: number; hint: string }>();
const emit = defineEmits<{ place: [place: Point]; saved: []; conflict: [text: string]; choose: [what: '' | 'seen' | 'pilot']; radius: [metres: number]; clearPilot: [] }>();

/** Time of the server: the clock of a tablet can be wrong, and the calculation runs over there */
const now = () => Date.now() / 1000 + props.offset;
const input = props.input;
const form = reactive({
    what: input?.what ?? 'person', wentUnder: input ? input.wentUnder : null as boolean | null, radius: input?.radius ?? 50,
    time: input?.latest ?? null as number | null, span: input ? Math.round((input.latest - input.earliest) / 60) : 0,
    flow: input?.flow ?? 'unknown', isSheltered: input?.isSheltered ?? false, isBarrierClosed: input?.isBarrierClosed ?? false, windSpeed: input?.windSpeed ?? '' as number | '', windFrom: input?.windFrom ?? '' as number | '',
    aircraft: input?.aircraft ?? 'M30T', battery: input?.battery ?? 95
});
const problem = ref('');
const busy = ref(false);
const details = ref(false);
const isPerson = computed(() => props.options.objects.find(item => item.id === form.what)?.isPerson ?? true);
watch(() => form.radius, radius => emit('radius', radius), { immediate: true });
// Nobody taps more exactly than a finger is wide
watch(() => props.accuracy, metres => { if (metres > form.radius) form.radius = RADII.find(item => item.metres >= metres)?.metres ?? 1500; });

const AGO = [{ minutes: 0, name: 'gerade' }, { minutes: 15, name: '15 min' }, { minutes: 30, name: '30 min' }, { minutes: 60, name: '1 h' }];
const SPANS = [{ minutes: 0, name: 'genau' }, { minutes: 10, name: 'bis zu 10 min früher' }, { minutes: 30, name: 'bis zu 30 min früher' }, { minutes: 60, name: 'bis zu 1 h früher' }, { minutes: 180, name: 'bis zu 3 h früher' }, { minutes: 720, name: 'bis zu 12 h früher' }];
const spans = computed(() => (SPANS.some(span => span.minutes === form.span) ? SPANS : [...SPANS, { minutes: form.span, name: `bis zu ${form.span} min früher` }]));
const RADII = [{ metres: 20, name: 'genau hier' }, { metres: 50, name: 'auf 50 m' }, { metres: 150, name: 'auf 150 m' }, { metres: 500, name: 'auf 500 m' }, { metres: 1500, name: 'auf 1,5 km' }];
const SECTORS = ['Nord', 'Nordost', 'Ost', 'Südost', 'Süd', 'Südwest', 'West', 'Nordwest'].map((name, i) => ({ name, degrees: i * 45 }));

// "14:05" and a day: the clock of the person who saw it, not a date in the future
const local = computed({
    get() {
        if (form.time === null) return '';
        const time = new Date(form.time * 1000);
        return new Date(time.getTime() - time.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
    },
    set(text: string) {
        form.time = text ? new Date(text).getTime() / 1000 : null;
        isAgo.value = -1;
        isTimeEntered.value = true;
    }
});
const isAgo = ref(-1);
/** Somebody has entered the time in this form, even if it is the same as before */
const isTimeEntered = ref(!input);
const ago = (minutes: number) => {
    form.time = Math.floor(now() - minutes * 60);
    isAgo.value = minutes;
    isTimeEntered.value = true;
};

/** Only in the demo: near the made-up drone on the Ems-Jade-Kanal */
function example() {
    emit('place', [53.39652, 7.28213]);
    ago(45);
}

async function save() {
    if (!props.place) { problem.value = 'Tippe zuerst auf der Karte an, wo zuletzt gesehen.'; return; }
    if (form.time === null) { problem.value = 'Trage ein, wann zuletzt gesehen.'; return; }
    // A field in the closed part would refuse the form without a word
    if (form.windFrom !== '' && form.windSpeed === '') { problem.value = 'Eigener Wind: Trage zur Richtung auch die Stärke in m/s ein.'; details.value = true; return; }
    if (typeof form.windSpeed !== 'number' && form.windSpeed !== '') { problem.value = 'Eigener Wind: Trage eine Zahl in m/s ein.'; details.value = true; return; }
    if (typeof form.battery !== 'number' || form.battery < 10 || form.battery > 100) { problem.value = 'Akku beim Start: Trage 10 bis 100 % ein.'; details.value = true; return; }
    busy.value = true;
    problem.value = '';
    try {
        await put('/search', {
            id: props.open?.id ?? null, version: props.open?.version ?? null,
            place: props.place, radius: form.radius, latest: form.time, earliest: form.time - form.span * 60, what: form.what, wentUnder: isPerson.value ? form.wentUnder : false,
            flow: form.flow, isSheltered: form.isSheltered, isBarrierClosed: form.isBarrierClosed, windSpeed: form.windSpeed === '' ? null : form.windSpeed, windFrom: form.windFrom === '' ? null : form.windFrom,
            pilot: props.pilot, aircraft: form.aircraft, battery: form.battery, isTimeEntered: isTimeEntered.value
        });
        emit('saved');
    } catch (error) {
        if (error instanceof Conflict) emit('conflict', error.message);
        else problem.value = message(error);
    } finally {
        busy.value = false;
    }
}
</script>

<template>
    <form class="card pad stack" novalidate @submit.prevent="save">
        <h1>{{ input ? 'Angaben ändern' : 'Neue Suche' }}</h1>
        <div class="field">
            <span class="label">1. Wo zuletzt gesehen?</span>
            <div v-if="choosing === 'seen'" class="note" role="status">{{ hint || 'Tippe die Stelle auf der Karte an.' }}<template v-if="session.demo"> <button type="button" class="link" @click="example">Beispiel nehmen</button></template></div>
            <div v-else class="with-button">
                <select v-model="form.radius" aria-label="Wie genau ist die Stelle?">
                    <option v-for="item in RADII" :key="item.metres" :value="item.metres">{{ item.name }}</option>
                    <option v-if="!RADII.some(item => item.metres === form.radius)" :value="form.radius">auf {{ form.radius }} m</option>
                </select>
                <button type="button" class="btn" @click="emit('choose', 'seen')">Stelle ändern</button>
            </div>
        </div>
        <div class="field">
            <span class="label">2. Vor wie langer Zeit zuletzt gesehen?</span>
            <div class="choice ago"><button v-for="item in AGO" :key="item.minutes" type="button" class="chip" :aria-pressed="isAgo === item.minutes" @click="ago(item.minutes)">{{ item.name }}</button></div>
            <div class="when">
                <input id="time" v-model="local" type="datetime-local" aria-label="Tag und Uhrzeit" @input="isTimeEntered = true">
                <select v-model="form.span" aria-label="Wie genau ist die Uhrzeit?"><option v-for="span in spans" :key="span.minutes" :value="span.minutes">{{ span.name }}</option></select>
            </div>
            <label v-if="input?.notCompared" class="check"><input v-model="isTimeEntered" type="checkbox"> Uhrzeit geprüft, sie stimmt</label>
            <p v-if="form.time !== null" class="when-text">{{ form.span ? `${moment(form.time - form.span * 60)} bis ${moment(form.time)}` : moment(form.time) }}</p>
        </div>
        <div class="field">
            <label for="what">3. Wer oder was?</label>
            <select id="what" v-model="form.what"><option v-for="item in options.objects" :key="item.id" :value="item.id">{{ item.name }}</option></select>
            <div v-if="isPerson" class="choice" role="group" aria-label="Schwimmt die Person noch?">
                <button type="button" class="chip" :aria-pressed="form.wentUnder === false" @click="form.wentUnder = false">schwimmt</button>
                <button type="button" class="chip" :aria-pressed="form.wentUnder === true" @click="form.wentUnder = true">unter&shy;gegangen</button>
                <button type="button" class="chip" :aria-pressed="form.wentUnder === null" @click="form.wentUnder = null">weiß nicht</button>
            </div>
        </div>
        <details :open="details" @toggle="details = ($event.target as HTMLDetailsElement).open">
            <summary>Genauer: Strömung, Wind, Drohne</summary>
            <div class="stack">
                <div class="field"><label for="flow">Bewegt sich das Wasser im Kanal?</label><select id="flow" v-model="form.flow"><option v-for="flow in options.flows" :key="flow.id" :value="flow.id">{{ flow.name }}</option></select></div>
                <label class="check"><input v-model="form.isSheltered" type="checkbox"> Bäume oder Häuser am Kanal</label>
                <label class="check"><input v-model="form.isBarrierClosed" type="checkbox"> Emssperrwerk oder Ledasperrwerk ist zu</label>
                <div class="field">
                    <span class="label">Eigener Windwert statt der Vorhersage</span>
                    <div class="when">
                        <input v-model.number="form.windSpeed" type="number" min="0" max="40" step="0.5" inputmode="decimal" placeholder="m/s" aria-label="Wind in m/s">
                        <select v-model="form.windFrom" aria-label="Wind aus"><option value="">Richtung unbekannt</option><option v-for="sector in SECTORS" :key="sector.degrees" :value="sector.degrees">aus {{ sector.name }}</option></select>
                    </div>
                </div>
                <div class="field">
                    <span class="label">Startplatz der Drohne</span>
                    <p v-if="choosing === 'pilot'" class="note" role="status">{{ hint || 'Tippe den Startplatz auf der Karte an.' }}</p>
                    <div v-else class="actions">
                        <button type="button" class="btn btn-small" @click="emit('choose', 'pilot')">{{ pilot ? 'Ändern' : 'Auf der Karte wählen' }}</button>
                        <button v-if="pilot" type="button" class="btn btn-small" @click="emit('clearPilot')">Wie letzte Stelle</button>
                        <span v-else class="hint">Jetzt: an der letzten Stelle</span>
                    </div>
                </div>
                <div class="when">
                    <div class="field"><label for="aircraft">Drohne</label><select id="aircraft" v-model="form.aircraft"><option v-for="type in options.aircraft" :key="type.id" :value="type.id">{{ type.name }}</option></select></div>
                    <div class="field"><label for="battery">Akku beim Start, %</label><input id="battery" v-model.number="form.battery" type="number" min="10" max="100" inputmode="numeric" required></div>
                </div>
            </div>
        </details>
        <p v-if="problem" class="note note-stop" role="alert">{{ problem }}</p>
        <button type="submit" class="btn btn-primary btn-big" :disabled="busy">{{ input ? 'Neu rechnen' : 'Suchgebiet zeigen' }}</button>
        <slot />
    </form>
</template>
