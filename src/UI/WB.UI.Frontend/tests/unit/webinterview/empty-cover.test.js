import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { test } from 'node:test'
import { SourceTextModule, SyntheticModule } from 'node:vm'
import { createMemoryHistory, createRouter } from 'vue-router'
import { createStore } from 'vuex'
import route from '../../../src/shared/stores/store.routeParams.js'

const source = await readFile(new URL('../../../src/webinterview/stores/store.actions.js', import.meta.url), 'utf8')
const routerSource = await readFile(new URL('../../../src/webinterview/router/index.js', import.meta.url), 'utf8')
const reviewSource = await readFile(new URL('../../../src/hqapp/Views/HQ/Interview/index.js', import.meta.url), 'utf8')

async function setup(firstSectionId, isEnabled = false, details = () => ({ firstSectionId }), hasFeedback = false) {
    const api = { get: async name => name === 'getPrefilledEntities'
        ? { hasAnyQuestions: false, firstSectionId, hasFeedback, entities: ['NavigationButton'], details: [] }
        : name === 'getInterviewDetails' ? details() : isEnabled }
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

    const store = createStore({
        state: { webinterview: { firstSectionId: 'stale' } },
        modules: { route: { ...route, state: { ...route.state } } },
        mutations: {
            SET_SECTION_DATA: (state, entities) => { state.entities = entities },
            SET_ENTITIES_DETAILS: () => {},
        },
        actions: module.namespace.default,
    })
    const routeModule = new SourceTextModule(routerSource, {
        importModuleDynamically: async () => {
            const component = new SyntheticModule(['default'], function () { this.setExport('default', {}) })
            await component.link(() => {})
            await component.evaluate()
            return component
        },
    })
    await routeModule.link(specifier => {
        const values = specifier === 'vue-router'
            ? { createRouter, createWebHistory: createMemoryHistory }
            : { config: { coverPageId: null } }
        return new SyntheticModule(Object.keys(values), function () {
            for (const [key, value] of Object.entries(values)) this.setExport(key, value)
        })
    })
    await routeModule.evaluate()
    const router = routeModule.namespace.default(store)
    let navigation
    const replace = router.replace.bind(router)
    router.replace = location => navigation = replace(location)
    return { store, router, api, navigation: () => navigation }
}

globalThis.document = { getElementById: () => null }

for (const firstSectionId of ['first', null]) {
    test(`empty cover and disabled section redirect with first section ${firstSectionId}`, async () => {
        const { store, router, navigation } = await setup(firstSectionId)
        await router.push('/interview/Cover')
        await store.dispatch('fetchSectionEntities')
        await navigation()
        assert.equal(router.currentRoute.value.name, firstSectionId ? 'section' : 'complete')
        assert.equal(router.currentRoute.value.params.sectionId, firstSectionId || undefined)

        await router.push('/interview/Section/disabled')
        await store.dispatch('fetchSectionEnabledStatus')
        await navigation()
        assert.equal(router.currentRoute.value.name, firstSectionId ? 'section' : 'complete')
        assert.equal(router.currentRoute.value.params.sectionId, firstSectionId || undefined)
        assert.equal(router.currentRoute.value.params.interviewId, 'interview')
    })
}

test('refreshing Complete does not request Cover data or redirect', async () => {
    const { store, router, api, navigation } = await setup('first')
    await router.push('/interview/Complete')
    api.get = () => assert.fail('Complete has no section to refresh')
    await store.dispatch('fetchSectionEntities')
    assert.equal(navigation(), undefined)
    assert.equal(router.currentRoute.value.name, 'complete')
})

test('a pending empty Cover response does not redirect away from Complete', async () => {
    const { store, router, api, navigation } = await setup('first')
    await router.push('/interview/Cover')
    const pending = Promise.withResolvers()
    api.get = () => pending.promise
    const refresh = store.dispatch('fetchSectionEntities')
    await router.push('/interview/Complete')
    pending.resolve({ hasAnyQuestions: false, firstSectionId: 'first' })
    await refresh
    assert.equal(navigation(), undefined)
    assert.equal(router.currentRoute.value.name, 'complete')
})

test('legacy cover keeps supervisor feedback and the navigation button without prefilled questions', async () => {
    const { store, router, navigation } = await setup('first', false, undefined, true)
    await router.push('/interview/Cover')
    await store.dispatch('fetchSectionEntities')
    assert.equal(navigation(), undefined)
    assert.deepEqual(store.state.entities, ['NavigationButton'])
})

test('an enabled section does not redirect', async () => {
    const { store, router, navigation } = await setup('first', true)
    await router.push('/interview/Section/current')
    await store.dispatch('fetchSectionEnabledStatus')
    assert.equal(navigation(), undefined)
    assert.equal(router.currentRoute.value.params.sectionId, 'current')
})

test('a pending disabled-section redirect does not override later navigation', async () => {
    let resolveDetails
    const details = new Promise(resolve => { resolveDetails = resolve })
    const { store, router, navigation } = await setup('first', false, () => details)
    await router.push('/interview/Section/disabled')
    const checking = store.dispatch('fetchSectionEnabledStatus')
    await router.push('/interview/Section/other')
    resolveDetails({ firstSectionId: 'first' })
    await checking
    assert.equal(navigation(), undefined)
    assert.equal(router.currentRoute.value.params.sectionId, 'other')
})

async function createReviewRouter(store) {
    globalThis.window = { CONFIG: { model: { coverPageId: '' } } }
    const reviewModule = new SourceTextModule(reviewSource, {
        importModuleDynamically: async () => {
            const component = new SyntheticModule(['default'], function () { this.setExport('default', {}) })
            await component.link(() => {})
            await component.evaluate()
            return component
        },
    })
    await reviewModule.link(() => new SyntheticModule(['default'], function () { this.setExport('default', {}) }))
    await reviewModule.evaluate()
    const router = createRouter({
        history: createMemoryHistory(),
        routes: new reviewModule.namespace.default(store).routes,
    })
    router.beforeEach(to => { store.commit('SET_ROUTE', to) })
    return router
}

for (const path of ['', '/Cover', '/Section/newcover']) {
    test(`legacy HQ review cover "${path}" loads identifying questions`, async () => {
        const { store, api } = await setup('first')
        const router = await createReviewRouter(store)
        api.get = async name => {
            assert.equal(name, 'getPrefilledEntities')
            return { hasAnyQuestions: true, entities: ['question', 'NavigationButton'], details: [] }
        }
        await router.push(`/Interview/Review/interview${path}`)
        await store.dispatch('fetchSectionEntities')
        assert.deepEqual(store.state.entities, ['question', 'NavigationButton'])
    })
}

test('refreshing HQ review Overview does not request Cover data', async () => {
    const { store, api } = await setup('first')
    const router = await createReviewRouter(store)
    await router.push('/Interview/Review/interview/Overview')
    api.get = () => assert.fail('Overview has no section to refresh')
    await store.dispatch('fetchSectionEntities')
    assert.equal(store.state.entities, undefined)
})
