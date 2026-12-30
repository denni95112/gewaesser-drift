// Numbers and dates in German

export function number(value: number | null | undefined, digits = 0): string {
    return value === null || value === undefined ? '–' : value.toLocaleString('de-DE', { minimumFractionDigits: digits, maximumFractionDigits: digits });
}
const date = (seconds: number) => new Date(seconds * 1000);
export const day = (seconds: number) => date(seconds).toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit', year: '2-digit' });
export const clock = (seconds: number) => date(seconds).toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' });
export const distance = (metres: number | null) => (metres === null ? '–' : metres < 1000 ? `${number(Math.round(metres / 10) * 10)} m` : `${number(metres / 1000, 1)} km`);
export const message = (error: unknown) => (error instanceof Error ? error.message : String(error));
/** "heute, 14:05 Uhr", with the date as soon as it is not today */
export function moment(seconds: number): string {
    const then = date(seconds);
    const isToday = then.toDateString() === new Date().toDateString();
    return `${isToday ? 'heute' : then.toLocaleDateString('de-DE', { weekday: 'short', day: '2-digit', month: '2-digit' })}, ${clock(seconds)} Uhr`;
}
