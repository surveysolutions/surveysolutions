export default {
    state: {
        name: null,
        params: {},
    },

    actions: {

    },

    mutations: {
        SET_ROUTE(state, to) {
            state.name = to.name
            state.params = to.params
            state.hash = to.hash
        },
    },

    getters: {

    },
}
