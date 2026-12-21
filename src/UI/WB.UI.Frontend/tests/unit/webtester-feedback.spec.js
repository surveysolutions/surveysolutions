import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { test } from 'node:test'
import postcss from 'postcss'
import * as sass from 'sass'
import { getDecimalSeparator, getGroupSeparator } from '../../src/webinterview/components/questions/question_helpers.js'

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

test('numeric separators do not depend on the browser UI locale', () => {
    const originalToLocaleString = Number.prototype.toLocaleString
    const originalWindow = Object.getOwnPropertyDescriptor(globalThis, 'window')
    let inWebTesterMode = true
    globalThis.window = { CONFIG: { get inWebTesterMode() { return inWebTesterMode } } }

    Number.prototype.toLocaleString = function (locale) {
        assert.equal(locale, inWebTesterMode ? 'en-US' : undefined)
        if (locale === 'en-US')
            return this.valueOf() === 1111 ? '1,111' : '1.111'

        return this.valueOf() === 1111 ? '1٬111' : '1٫111'
    }

    try {
        assert.equal(getGroupSeparator({ useFormatting: true }), ',')
        assert.equal(getDecimalSeparator(), '.')

        inWebTesterMode = false
        assert.equal(getGroupSeparator({ useFormatting: true }), '٬')
        assert.equal(getDecimalSeparator(), '٫')
    } finally {
        Number.prototype.toLocaleString = originalToLocaleString
        if (originalWindow)
            Object.defineProperty(globalThis, 'window', originalWindow)
        else
            delete globalThis.window
    }
})
