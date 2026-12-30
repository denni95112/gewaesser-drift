<script setup lang="ts">
import L from 'leaflet';
import { onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue';
import { get, type Drone, type Point, type Search, type Water } from '../api';
import { distance } from '../text';

/** choosing: a tap on the map is a place */
const props = defineProps<{ search: Search | null; seen: Point | null; radius: number; pilot: Point | null; drones: Drone[]; choosing: boolean; close: number }>();
const emit = defineEmits<{ place: [place: Point, accuracy: number]; zoomed: [] }>();

// close: farther out a finger covers a kilometre, so the first tap only brings the place closer

const box = useTemplateRef<HTMLElement>('box');
const icon = (className: string, text = '') => L.divIcon({ className: '', html: `<div class="${className}">${text}</div>`, iconSize: [0, 0] });
let map: L.Map | null = null;
let observer: ResizeObserver | null = null;
let shownFor = '';
let moved = false; // by hand, then an update leaves the section as it is
let fitting = false; // not by hand
let tapTimer = 0;
let watersOf: L.LatLngBounds | null = null;
const waters = L.layerGroup();
const zones = L.layerGroup();
const marks = L.layerGroup();
const drones = L.layerGroup();
const still = { interactive: false, smoothFactor: 0.5 };

function drawSearch() {
    zones.clearLayers();
    marks.clearLayers();
    const { search } = props;
    for (const area of search?.areas ?? []) {
        L.polygon(area.rings, { className: 'zone-edge', weight: 7, fill: false, ...still }).addTo(zones);
        L.polygon(area.rings, { className: `area-${area.zone}`, weight: 4, ...still }).addTo(zones);
    }
    // A shore is searched like a river
    const shores = (search?.shores ?? []).map(shore => ({ ...shore, zone: shore.zone === 'shore' ? 'first' : 'then' }));
    for (const part of [...shores, ...(search?.stretches ?? [])]) {
        if (part.zone !== 'rest') L.polyline(part.line, { className: 'zone-edge', weight: part.zone === 'first' ? 13 : 8, ...still }).addTo(zones);
        L.polyline(part.line, { className: `zone-${part.zone}`, weight: part.zone === 'first' ? 8 : 4, ...still }).addTo(zones);
    }
    for (const bank of search?.banks ?? []) L.polyline(bank.line, { className: 'zone-bank', weight: 4, ...still }).addTo(zones);
    if (search?.measured) L.polyline([search.measured.from, search.measured.to], { className: 'measured', ...still }).addTo(zones);
    for (const end of search?.ends ?? []) L.marker(end.place, { icon: icon('map-end'), title: end.name, alt: end.name }).bindTooltip(`${end.name}, ${distance(end.distance)}`, { direction: 'top', offset: [0, -8] }).addTo(marks);
    if (props.seen) {
        L.circle(props.seen, { radius: props.radius, className: 'seen-radius', interactive: false }).addTo(marks);
        L.marker(props.seen, { icon: icon('map-seen'), alt: 'Zuletzt gesehen', interactive: false, zIndexOffset: 400 }).addTo(marks);
    }
    // The first place to take off is the one of the crew, the others are proposals
    const places = search ? search.takeOffs : [];
    places.forEach((place, i) => {
        // Assumed: at the last known place, there is already a mark
        if (i === 0 && !props.pilot) return;
        const name = `${i + 1}. Startplatz${place.road ? `: ${place.road}` : ''}, ${distance(place.metres)} erreichbar`;
        L.marker(place.place, { icon: icon('map-place', String(i + 1)), title: name, alt: name, zIndexOffset: 300 }).bindTooltip(name, { direction: 'top', offset: [0, -16] }).addTo(marks);
    });
    if (!places.length && props.pilot) L.marker(props.pilot, { icon: icon('map-place', '1'), alt: 'Startplatz', interactive: false }).addTo(marks);
    // New input: show all of it. An update by itself: only if a part has left the picture and nobody has moved the map
    const key = search ? JSON.stringify([search.id, search.input]) : '';
    if (key !== shownFor) {
        shownFor = key;
        showAll();
    } else if (search && !moved && map && !map.getBounds().contains(bounds(search))) showAll();
    checkHidden();
}

function drawDrones() {
    drones.clearLayers();
    for (const drone of props.drones) {
        if (!drone.place || (drone.age ?? 1e9) > 600) continue;
        L.marker(drone.place, { icon: icon(`map-drone${(drone.age ?? 0) > 30 ? ' old' : ''}`), alt: drone.name, title: drone.name, zIndexOffset: 500 }).bindTooltip(drone.name, { permanent: true, direction: 'right', offset: [10, 0], className: 'map-name' }).addTo(drones);
    }
}

/** A part of the area lies outside of the picture */
const hidden = ref(false);
function checkHidden() {
    const { search } = props;
    hidden.value = Boolean(map && search && !map.getBounds().contains(bounds(search)));
}

function bounds(search: Search): L.LatLngBounds {
    const parts = search.stretches.filter(part => part.zone !== 'rest');
    const points = [search.input.place, ...parts.flatMap(part => part.line), ...search.areas.flatMap(area => area.rings.flat()), ...search.shores.flatMap(shore => shore.line)];
    return L.latLngBounds(points);
}

function showAll() {
    if (!map || !props.search) return;
    moved = false;
    fitting = true;
    map.fitBounds(bounds(props.search), { padding: [40, 40], maxZoom: 16, animate: false });
    fitting = false;
    checkHidden();
}

function tap(event: L.LeafletMouseEvent) {
    if (!props.choosing) return;
    // A double tap only zooms
    clearTimeout(tapTimer);
    tapTimer = window.setTimeout(() => {
        if (!map) return;
        if (map.getZoom() < props.close) {
            map.setView(event.latlng, props.close);
            emit('zoomed');
            return;
        }
        const beside = map.containerPointToLatLng(map.latLngToContainerPoint(event.latlng).add([15, 0]));
        emit('place', [Number(event.latlng.lat.toFixed(6)), Number(event.latlng.lng.toFixed(6))], event.latlng.distanceTo(beside));
    }, 260);
}
defineExpose({ showAll });

/** Where the program knows a canal */
async function loadWaters() {
    if (!map) return;
    if (map.getZoom() < 12) {
        waters.clearLayers();
        watersOf = null;
        return;
    }
    const view = map.getBounds();
    if (watersOf?.contains(view)) return;
    const area = view.pad(0.5);
    try {
        const list = await get<Water[]>(`/waters?south=${area.getSouth()}&west=${area.getWest()}&north=${area.getNorth()}&east=${area.getEast()}`);
        waters.clearLayers();
        for (const water of list) L.polyline(water.line, { className: `water${water.isTidal ? ' tidal' : ''}`, ...still }).addTo(waters);
        watersOf = area;
    } catch { /* the map works without them, the next movement tries again */ }
}

onMounted(() => {
    map = L.map(box.value!).setView([53.38, 7.35], 10);
    map.attributionControl.setPrefix(false);
    L.control.scale({ imperial: false }).addTo(map);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 19, attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>' }).addTo(map);
    for (const layer of [waters, zones, marks, drones]) layer.addTo(map);
    map.on('click', tap);
    map.on('dblclick', () => clearTimeout(tapTimer));
    map.on('dragstart', () => { moved = true; });
    map.on('zoomstart', () => { if (!fitting) moved = true; });
    map.on('moveend', () => { void loadWaters(); checkHidden(); });
    observer = new ResizeObserver(() => map?.invalidateSize({ animate: false }));
    observer.observe(box.value!);
    drawSearch();
    drawDrones();
});
onBeforeUnmount(() => {
    observer?.disconnect();
    clearTimeout(tapTimer);
    map?.remove();
    map = null;
});
watch(() => [props.search, props.seen, props.radius, props.pilot], drawSearch);
watch(() => props.drones, drawDrones);
</script>

<template>
    <div :class="['map-frame', { choosing }]">
        <div ref="box" class="map" role="region" aria-label="Karte"></div>
        <button v-if="search" type="button" class="btn btn-small map-fit" @click="showAll">Alles zeigen</button>
        <p v-if="hidden" class="map-more" role="status">Das Gebiet geht außerhalb des Bildes weiter.</p>
    </div>
</template>
