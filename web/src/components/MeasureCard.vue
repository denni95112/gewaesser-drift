<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { post, remove, type Drone, type Search } from '../api';
import { message, number } from '../text';

/** Drift measured with the drone above something that floats */
const props = defineProps<{ search: Search; drones: Drone[]; droneProblem: string | null }>();
const emit = defineEmits<{ changed: [] }>();

const drone = ref('');
const chosen = computed(() => drone.value || props.drones.find(item => (item.age ?? 1e9) < 60)?.id || props.drones[0]?.id || '');
const speed = ref<number | ''>('');
const towards = ref<number | ''>('');
const problem = ref('');
const DIRECTIONS = ['Norden', 'Nordosten', 'Osten', 'Südosten', 'Süden', 'Südwesten', 'Westen', 'Nordwesten'].map((name, i) => ({ name, degrees: i * 45 }));
const measuring = computed(() => props.search.measuring);
// It stays open after a measurement, and opens by itself while somebody else measures
const isOpen = ref(false);
watch(() => measuring.value !== null, isMeasuring => { if (isMeasuring) isOpen.value = true; }, { immediate: true });
const seconds = computed(() => (measuring.value ? Math.max(0, props.search.now - measuring.value.since) : 0));

async function run(action: () => Promise<unknown>) {
    problem.value = '';
    try {
        await action();
    } catch (error) {
        problem.value = message(error);
    }
    emit('changed');
}
const start = () => run(() => post('/measure/start', { drone: chosen.value }));
const finish = () => run(() => post('/measure/finish'));
const cancel = () => run(() => post('/measure/cancel'));
const forget = () => run(() => remove('/measure'));
const manual = () => run(async () => {
    await post('/measure/manual', { metresPerMinute: speed.value, towards: towards.value });
    speed.value = '';
});
</script>

<template>
    <details class="card change" :open="isOpen" @toggle="isOpen = ($event.target as HTMLDetailsElement).open">
        <summary>Drift vor Ort messen</summary>
        <div class="pad stack">
            <template v-if="measuring">
                <p><strong>{{ measuring.drone }}</strong> misst seit {{ number(Math.floor(seconds / 60)) }}:{{ String(Math.floor(seconds % 60)).padStart(2, '0') }} min, bisher {{ number(measuring.metres) }} m.</p>
                <p class="hint">Kamera senkrecht nach unten, Gegenstand in der Bildmitte halten. Fünf Minuten sind gut.</p>
                <p v-if="measuring.problem" class="note" role="status">{{ measuring.problem }}</p>
                <div class="actions">
                    <button type="button" class="btn btn-primary" :disabled="measuring.problem !== null" @click="finish">Stopp und übernehmen</button>
                    <button type="button" class="btn" @click="cancel">Abbrechen</button>
                </div>
            </template>
            <template v-else>
                <p v-if="search.measuringEnded" class="note note-air">{{ search.measuringEnded }}</p>
                <p v-if="search.measured">Gemessen vor {{ number(search.measured.age / 60) }} min: {{ number(search.measured.speed * 60) }} m in der Minute nach {{ search.measured.towards }}. <button type="button" class="link" @click="forget">löschen</button></p>
                <p class="hint">Fünf bis zehn Orangen einwerfen, oder Schaum und Laub nehmen, das flach treibt. Die Drohne steht senkrecht darüber und fliegt mit.</p>
                <p v-if="droneProblem" class="note">{{ droneProblem }}</p>
                <template v-else-if="drones.length">
                    <div v-if="drones.length > 1" class="field"><label for="measure-drone">Drohne</label><select id="measure-drone" :value="chosen" @change="drone = ($event.target as HTMLSelectElement).value"><option v-for="item in drones" :key="item.id" :value="item.id">{{ item.name }}</option></select></div>
                    <div><button type="button" class="btn btn-primary" @click="start">Start{{ drones.length === 1 ? ` mit ${drones[0]!.name}` : '' }}</button></div>
                </template>
                <p v-else class="hint">Drohnen werden geladen…</p>
                <p v-if="search.kind !== 'canal'" class="hint">Mitten im Strom messen, nicht im Hafen oder zwischen Buhnen. Vom Ufer aus geht es hier nicht: Am Rand steht das Wasser fast.</p>
                <details v-else>
                    <summary>Vom Ufer gemessen eintragen</summary>
                    <p class="hint">Nur nahe der letzten Stelle.</p>
                    <form class="stack" @submit.prevent="manual">
                        <div class="when">
                            <input v-model.number="speed" type="number" min="0" max="200" step="0.5" placeholder="Meter in 1 min" aria-label="Meter in der Minute" required>
                            <select v-model="towards" aria-label="Treibt nach" required><option value="" disabled>treibt nach…</option><option v-for="item in DIRECTIONS" :key="item.degrees" :value="item.degrees">{{ item.name }}</option></select>
                        </div>
                        <div><button type="submit" class="btn">Eintragen</button></div>
                    </form>
                </details>
            </template>
            <p v-if="problem" class="note note-stop" role="alert">{{ problem }}</p>
        </div>
    </details>
</template>
