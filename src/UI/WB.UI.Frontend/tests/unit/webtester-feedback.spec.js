import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { test } from 'node:test'
import postcss from 'postcss'
import * as sass from 'sass'
import { getDecimalSeparator, getGroupSeparator } from '../../src/webinterview/components/questions/question_helpers.js'
import { getNumberLocale } from '../../src/shared/numberLocale.js'

const frontend = new URL('../../', import.meta.url)

test('WebTester error page declares its active culture and text direction', () => {
    const layout = readFileSync(
        new URL('../WB.UI.WebTester/Views/Error/_ErrorLayout.cshtml', frontend),
        'utf8'
    )

    assert.match(layout, /lang="@System\.Globalization\.CultureInfo\.CurrentUICulture\.Name"/)
    assert.match(layout, /CurrentUICulture\.TextInfo\.IsRightToLeft \? "rtl" : "ltr"/)
})

test('WebTester RTL date picker uses RTL calendar controls and right alignment', async () => {
    const stylesheet = sass.compile(
        fileURLToPath(new URL('src/assets/css/_web-interview-rtl.scss', frontend)),
        { logger: sass.Logger.silent }
    ).css
    const root = postcss.parse(stylesheet)

    const declarations = selector => {
        const values = {}
        root.walkRules(rule => {
            if (rule.selector !== selector) return
            rule.walkDecls(declaration => {
                values[declaration.prop] = declaration.value
            })
        })
        return values
    }

    assert.equal(declarations('html[dir=rtl] .webtester .flatpickr-calendar').direction, 'rtl')
    assert.equal(declarations('html[dir=rtl] .webtester .flatpickr-calendar .flatpickr-prev-month').right, '0')
    assert.equal(declarations('html[dir=rtl] .webtester .flatpickr-calendar .flatpickr-prev-month').transform, 'scaleX(-1)')
    assert.equal(declarations('html[dir=rtl] .webtester .flatpickr-calendar .flatpickr-next-month').left, '0')
    assert.equal(declarations('html[dir=rtl] .webtester .flatpickr-calendar .flatpickr-next-month').transform, 'scaleX(-1)')

    const dateTime = readFileSync(
        new URL('src/webinterview/components/questions/DateTime.vue', frontend),
        'utf8'
    )
    assert.match(dateTime, /position: window\.CONFIG\?\.inWebTesterMode && document\.documentElement\.dir === 'rtl'\s*\? 'auto right'/)
})

test('audio modal close control uses a WebInterview translation available to WebTester', () => {
    const audio = readFileSync(
        new URL('src/webinterview/components/questions/Audio.vue', frontend),
        'utf8'
    )

    assert.match(audio, /aria-label="\$t\('WebInterviewUI\.Cancel'\)"/)
    assert.doesNotMatch(audio, /Pages\.CloseLabel/)
})

test('numeric separators use a fixed format only on right-to-left WebTester pages', () => {
    const originalToLocaleString = Number.prototype.toLocaleString
    const originalWindow = Object.getOwnPropertyDescriptor(globalThis, 'window')
    const originalDocument = Object.getOwnPropertyDescriptor(globalThis, 'document')
    let inWebTesterMode = true
    let dir = 'rtl'
    globalThis.window = { CONFIG: { get inWebTesterMode() { return inWebTesterMode } } }
    Object.defineProperty(globalThis, 'document', {
        configurable: true,
        value: { documentElement: { get dir() { return dir } } },
    })

    const fixed = () => inWebTesterMode && dir === 'rtl'
    Number.prototype.toLocaleString = function (locale) {
        assert.equal(locale, fixed() ? 'en-US' : undefined)
        if (locale === 'en-US')
            return this.valueOf() === 1111 ? '1,111' : '1.111'

        return this.valueOf() === 1111 ? '1 111' : '1,111'
    }

    try {
        assert.equal(getGroupSeparator({ useFormatting: true }), ',')
        assert.equal(getDecimalSeparator(), '.')

        dir = 'ltr'
        assert.equal(getGroupSeparator({ useFormatting: true }), ' ')
        assert.equal(getDecimalSeparator(), ',')

        inWebTesterMode = false
        dir = 'rtl'
        assert.equal(getGroupSeparator({ useFormatting: true }), ' ')
        assert.equal(getDecimalSeparator(), ',')
    } finally {
        Number.prototype.toLocaleString = originalToLocaleString
        if (originalWindow)
            Object.defineProperty(globalThis, 'window', originalWindow)
        else
            delete globalThis.window
        if (originalDocument)
            Object.defineProperty(globalThis, 'document', originalDocument)
        else
            delete globalThis.document
    }
})

test('HQ report numbers use a fixed format only on right-to-left pages', () => {
    const originalDocument = Object.getOwnPropertyDescriptor(globalThis, 'document')
    const originalNavigator = Object.getOwnPropertyDescriptor(globalThis, 'navigator')
    let dir = 'ltr'
    Object.defineProperty(globalThis, 'document', {
        configurable: true,
        value: { documentElement: { get dir() { return dir } } },
    })
    Object.defineProperty(globalThis, 'navigator', {
        configurable: true,
        value: { languages: ['fr-FR'], language: 'fr-FR' },
    })

    try {
        assert.equal(getNumberLocale(), 'fr-FR')
        dir = 'rtl'
        assert.equal(getNumberLocale(), 'en-US')
    } finally {
        if (originalDocument)
            Object.defineProperty(globalThis, 'document', originalDocument)
        else
            delete globalThis.document
        if (originalNavigator)
            Object.defineProperty(globalThis, 'navigator', originalNavigator)
        else
            delete globalThis.navigator
    }
})
