// Data of the server. Times in seconds since 1970, places as [latitude, longitude]

export type Point = [number, number];
export interface Session { version: string; demo: boolean; setUp: boolean; loggedIn: boolean; hasUpdate: boolean }
export interface Choice { id: string; name: string }
export interface Options { now: number; objects: (Choice & { isPerson: boolean })[]; flows: Choice[]; aircraft: Choice[]; source: string }
export interface SearchInput {
    place: Point; radius: number; earliest: number; latest: number; what: string; wentUnder: boolean | null; flow: string; isSheltered: boolean; isBarrierClosed: boolean;
    windSpeed: number | null; windFrom: number | null; pilot: Point | null; aircraft: string; battery: number;
    /** Entered while nobody had compared the clock of the server */
    notCompared?: object | null;
}
export interface LinePart { zone: 'first' | 'then' | 'rest' | 'bank' | 'shore' | 'shore-then'; name: string; width: number; line: Point[] }
export interface Structure { place: Point; kind: string; name: string; distance: number }
export interface TakeOff { place: Point; road: string; metres: number; minutes: number; batteries: number }
/** What stands in UAV-BOS. mission is empty if none is chosen any more */
export interface Drawing { mission: string; name: string; text: string; failed: boolean; isDrawn: boolean }
export interface Measured { from: Point; to: Point; speed: number; towards: string; age: number; weight: number }
export interface Measuring { drone: string; since: number; metres: number; positions: number; problem: string | null }
export interface Search {
    id: number; version: number; input: SearchInput; now: number; calculatedAt: number; nextAt: number; until: number; kind: 'canal' | 'river' | 'tidal' | 'none'; report: { title: string; value: string; details: string[]; hints: string[]; basis: string[]; warnings: string[] };
    areas: { zone: 'first' | 'then'; rings: Point[][] }[]; shores: LinePart[]; stretches: LinePart[]; banks: LinePart[]; ends: Structure[]; takeOffs: TakeOff[]; measured: Measured | null; measuring: Measuring | null; measuringEnded: string | null; drawing: Drawing | null; handover: string;
}
export interface Mission { id: string; name: string }
export interface Drone { id: string; name: string; type: string | null; place: Point | null; battery: number | null; height: number | null; age: number | null }
export interface Water { isTidal: boolean; line: Point[] }
export interface Settings { uavBosUrl: string; hasUavBosKey: boolean; flight: { floor: number; returnHeight: number; minHeadwind: number; coldFloor: boolean }; maxDistance: number | null; leitstelle: string; unitName: string }

/** Somebody else has changed or ended the search in the meantime */
export class Conflict extends Error {}

let onLogout = () => {};
export function setLogoutHandler(handler: () => void) { onLogout = handler; }

/** Throws an Error with a text for the user */
export async function request<T = void>(method: 'GET' | 'POST' | 'PUT' | 'DELETE', path: string, body?: unknown): Promise<T> {
    const abort = new AbortController();
    const timer = setTimeout(() => abort.abort(), 20000);
    let response: Response;
    let text: string;
    try {
        response = await fetch(`/api${path}`, {
            method, signal: abort.signal, cache: 'no-store', headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'drift' },
            ...(body === undefined ? {} : { body: JSON.stringify(body) })
        });
        text = await response.text();
    } catch {
        throw new Error('Keine Verbindung zum Server.');
    } finally {
        clearTimeout(timer);
    }
    let data: unknown = null;
    try { data = text ? JSON.parse(text) : null; } catch { /* handled below */ }
    if (response.ok) return data as T;
    if (response.status === 401) onLogout();
    if (response.status === 409) throw new Conflict((data as { error?: string } | null)?.error ?? 'Jemand anderes war schneller.');
    throw new Error((data as { error?: string } | null)?.error ?? `Der Server meldet einen Fehler (${response.status}).`);
}
export const get = <T>(path: string) => request<T>('GET', path);
export const post = <T = void>(path: string, body: unknown = {}) => request<T>('POST', path, body);
export const put = <T = void>(path: string, body: unknown = {}) => request<T>('PUT', path, body);
export const remove = (path: string) => request('DELETE', path);
