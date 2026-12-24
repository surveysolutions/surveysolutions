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

// The part of DOM that an inline Flatpickr needs to build its day grid and handle keys.
class FakeElement {
    constructor(tag) {
        Object.assign(this, { tagName: tag.toUpperCase(), nodeType: 1, className: '', style: {}, children: [], listeners: {} })
        const names = () => this.className.split(' ').filter(Boolean)
        this.classList = {
            add: name => { this.className = [...names(), name].join(' ') },
            remove: name => { this.className = names().filter(item => item !== name).join(' ') },
            contains: name => names().includes(name),
        }
    }
    get firstChild() { return this.children[0] }
    get offsetWidth() { return 0 }
    set innerHTML(value) { this.children = [] }
    set textContent(value) { this.text = value; this.children = [] }
    get textContent() { return this.text }
    appendChild(child) {
        for (const item of child.tagName === '#FRAGMENT' ? child.children : [child]) {
            item.parentNode = this
            this.children.push(item)
        }
        return child
    }
    removeChild(child) { this.children = this.children.filter(item => item !== child) }
    insertBefore(child) { return this.appendChild(child) }
    contains(node) {
        return node === this || this.children.some(child => child.contains(node))
    }
    setAttribute(name, value) { this[name] = value }
    getAttribute(name) { return this[name] ?? null }
    removeAttribute(name) { delete this[name] }
    hasAttribute(name) { return name in this }
    addEventListener(name, handler) { (this.listeners[name] ??= []).push(handler) }
    removeEventListener() { }
    dispatchEvent() { }
    getRootNode() { return document }
    getElementsByTagName(tag) {
        return this.children.flatMap(child => [...(child.tagName === tag.toUpperCase() ? [child] : []), ...child.getElementsByTagName(tag)])
    }
    focus() { document.activeElement = this }
}

test('WebTester RTL date picker moves focus in the direction of the pressed arrow key', async () => {
    const stylesheet = sass.compile(
        fileURLToPath(new URL('src/assets/css/_web-interview-rtl.scss', frontend)),
        { logger: sass.Logger.silent }
    ).css
    const gridDirection = part => {
        let direction
        postcss.parse(stylesheet).walkRules(rule => {
            if (!rule.selectors.includes(`html[dir=rtl] .webtester .flatpickr-calendar ${part}`)) return
            rule.walkDecls('direction', declaration => { direction = declaration.value })
        })
        return direction ?? 'rtl'
    }
    assert.equal(gridDirection('.flatpickr-weekdays'), gridDirection('.flatpickr-days'))

    const globals = ['window', 'document', 'navigator', 'Node', 'HTMLElement', 'HTMLCollection', 'NodeList']
    const originals = globals.map(name => [name, Object.getOwnPropertyDescriptor(globalThis, name)])
    const define = (name, value) => Object.defineProperty(globalThis, name, { configurable: true, writable: true, value })
    const fakeDocument = new FakeElement('document')
    fakeDocument.createElement = tag => new FakeElement(tag)
    fakeDocument.createDocumentFragment = () => new FakeElement('#fragment')
    fakeDocument.body = new FakeElement('body')
    const fakeWindow = new FakeElement('window')
    fakeWindow.document = fakeDocument
    fakeWindow.navigator = { userAgent: 'Chrome' }
    define('window', fakeWindow)
    define('document', fakeDocument)
    define('navigator', fakeWindow.navigator)
    for (const name of ['Node', 'HTMLElement', 'HTMLCollection', 'NodeList'])
        define(name, FakeElement)

    try {
        const { default: flatpickr } = await import('flatpickr')
        const input = fakeDocument.body.appendChild(new FakeElement('input'))
        const calendar = flatpickr(input, { inline: true, defaultDate: new Date(2026, 5, 17) })
        const days = calendar.days.children
        const press = keyCode => calendar.calendarContainer.listeners.keydown.forEach(handler =>
            handler({ keyCode, target: document.activeElement, preventDefault() { }, stopPropagation() { } }))
        const visualStep = gridDirection('.flatpickr-days') === 'ltr' ? 1 : -1

        const start = days.indexOf(calendar.selectedDateElem)
        calendar.selectedDateElem.focus()
        press(39)
        assert.equal((days.indexOf(document.activeElement) - start) * visualStep, 1, 'Right Arrow moves focus right')
        press(37)
        press(37)
        assert.equal((days.indexOf(document.activeElement) - start) * visualStep, -1, 'Left Arrow moves focus left')
    } finally {
        for (const [name, descriptor] of originals) {
            if (descriptor)
                Object.defineProperty(globalThis, name, descriptor)
            else
                delete globalThis[name]
        }
    }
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
