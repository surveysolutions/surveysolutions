import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { test } from 'node:test'
import { SourceTextModule, SyntheticModule } from 'node:vm'

const source = await readFile(new URL('../../../src/webinterview/stores/store.actions.js', import.meta.url), 'utf8')

async function setup(firstSectionId) {
    const api = { get: async name => name === 'getPrefilledEntities'
        ? { hasAnyQuestions: false, firstSectionId }
        : false }
    const dependencies = {
        'lodash-es': { map: () => {}, debounce: fn => fn, uniq: () => {}, forEach: () => {} },
        '../helpers': { batchedAction: fn => fn },
        '../api/http': { api },
        '../components/signalr/core.signalr': { hubApi: {} },
        '~/shared/config': { config: {} },
        '@/shared/modal': { default: {} },
        '~/shared/plugins/locale': { $t: () => {} },
    }
    const module = new SourceTextModule(source)
    await module.link(specifier => {
        const values = dependencies[specifier]
        return new SyntheticModule(Object.keys(values), function () {
            for (const [key, value] of Object.entries(values)) this.setExport(key, value)
        })
    })
    await module.evaluate()
    return module.namespace.default
}

for (const firstSectionId of ['first', null]) {
    test(`empty cover and disabled section redirect with first section ${firstSectionId}`, async () => {
        const actions = await setup(firstSectionId)
        const routes = []
        const dispatch = (name, route) => routes.push(JSON.parse(JSON.stringify(route)))
        await actions.fetchSectionEntities({ dispatch, rootState: { route: { params: {} } } })
        assert.deepEqual(routes.pop(), firstSectionId
            ? { name: 'section', params: { sectionId: firstSectionId } }
            : { name: 'complete' })

        await actions.fetchSectionEnabledStatus({
            dispatch,
            state: { firstSectionId },
            rootState: { route: { params: { interviewId: 'interview', sectionId: 'disabled' } } },
        })
        assert.deepEqual(routes.pop(), firstSectionId
            ? { name: 'section', params: { interviewId: 'interview', sectionId: firstSectionId } }
            : { name: 'complete', params: { interviewId: 'interview' } })
    })
}
