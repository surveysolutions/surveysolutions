// Right-to-left pages show numbers in a fixed format, left-to-right pages keep the browser locale separators.
export function getNumberLocale() {
    if (typeof document !== 'undefined' && document.documentElement?.dir === 'rtl')
        return 'en-US'
    if (typeof navigator === 'undefined')
        return undefined
    return (navigator.languages && navigator.languages[0]) || navigator.language || navigator.userLanguage
}
