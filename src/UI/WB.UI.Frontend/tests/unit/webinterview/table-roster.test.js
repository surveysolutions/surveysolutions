import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { test } from 'node:test'
import { SourceTextModule, SyntheticModule } from 'node:vm'
import { parse } from '@vue/compiler-sfc'
import { compile, createRenderer, h, nextTick, reactive } from 'vue'

test('table roster switches layouts when the instance count crosses 20', async () => {
    const source = await readFile(new URL('../../../src/webinterview/components/questions/TableRoster.vue', import.meta.url), 'utf8')
    const { descriptor } = parse(source)
    const roster = reactive({ title: 'Roster', questions: [], instances: [] })
    let activeHeaders = 0
    let headerStarts = 0
    const grid = { props: ['domLayout'], render: () => h('div') }
    const dependencies = {
        '../mixins': { entityDetails: { computed: { $me: () => roster, hash: () => '' } } },
        'lodash-es': { debounce: fn => fn, every: () => {}, some: () => {}, map: (items, fn) => items.map(fn) },
        './agGrid': {
            AgGridVue: grid,
            agGridTheme: 'legacy',
            GridContext: class {},
            stickGridHeaderToPage: () => {
                headerStarts++
                activeHeaders++
                return () => activeHeaders--
            },
        },
    }
    const module = new SourceTextModule(descriptor.script.content)
    await module.link(specifier => {
        const exports = dependencies[specifier] ?? { default: {} }
        return new SyntheticModule(Object.keys(exports), function () {
            for (const [key, value] of Object.entries(exports)) this.setExport(key, value)
        })
    })
    await module.evaluate()
    const component = module.namespace.default
    component.render = compile(descriptor.template.content)
    const renderer = createRenderer({
        createElement: type => ({ type, children: [] }),
        createText: text => ({ text }),
        createComment: text => ({ text }),
        setText: (node, text) => { node.text = text },
        setElementText: (node, text) => { node.text = text },
        parentNode: node => node.parent,
        nextSibling: () => null,
        insert: (node, parent) => { node.parent = parent; parent.children.push(node) },
        remove: node => { node.parent.children.splice(node.parent.children.indexOf(node), 1) },
        patchProp: (node, key, previous, value) => { node[key] = value },
    })
    const app = renderer.createApp(component)
    app.config.globalProperties.$store = { getters: {}, state: { route: {} } }
    const vm = app.mount({ children: [] })
    const setCount = async count => {
        roster.instances = Array.from({ length: count }, (_, i) => ({ rosterVector: String(i) }))
        await nextTick()
        await nextTick()
    }

    await setCount(20)
    assert.equal(vm.$refs.tableRoster.domLayout, 'autoHeight')
    assert.equal(vm.$refs.tableRoster.$attrs.style.height, '')
    assert.equal(headerStarts, 1)

    await setCount(21)
    assert.equal(vm.$refs.tableRoster.domLayout, 'normal')
    assert.equal(vm.$refs.tableRoster.$attrs.style.height, '1024px')
    assert.equal(vm.rowData.length, 21)
    assert.equal(headerStarts, 2)
    assert.equal(activeHeaders, 1)

    await setCount(100)
    assert.equal(vm.$refs.tableRoster.domLayout, 'normal')
    assert.equal(headerStarts, 2)

    await setCount(20)
    assert.equal(vm.$refs.tableRoster.domLayout, 'autoHeight')
    assert.equal(vm.$refs.tableRoster.$attrs.style.height, '')
    assert.equal(headerStarts, 3)
    assert.equal(activeHeaders, 1)

    await setCount(0)
    assert.equal(vm.$refs.tableRoster, null)
    await setCount(21)
    assert.equal(vm.$refs.tableRoster.domLayout, 'normal')
    assert.equal(activeHeaders, 1)

    app.unmount()
    assert.equal(activeHeaders, 0)
})
