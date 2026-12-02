<template>
    <div class="question table-view scroller" :id="hash" v-if="rowData.length > 0">
        <div class="question-editor">
            <h5>
                <a class="open-designer" v-if="this.$config.inWebTesterMode && name" href="javascript:void(0);"
                    @click="openDesigner($me.id)" v-dompurify-html="'[' + name + ']'"></a>
                <span v-dateTimeFormatting v-dompurify-html="title"></span>
            </h5>
            <div class="information-block instruction" v-if="instructions">
                <p v-dateTimeFormatting v-dompurify-html="instructions"></p>
            </div>
        </div>
        <ag-grid-vue ref="matrixRoster" class="ag-theme-customStyles roster-matrix" domLayout="autoHeight"
            :rowHeight="40" :headerHeight="50" :defaultColDef="defaultColDef" :columnDefs="columnDefs"
            :rowData="rowData" :grid-options="gridOptions" @grid-ready="onGridReady"
            @first-data-rendered="autosizeRosterTitleColumn" @row-data-updated="autosizeRosterTitleColumn"
            @column-resized="autosizeHeaders"></ag-grid-vue>
    </div>
</template>

<script lang="js">
/* eslint-disable vue/no-unused-components */
import { entityDetails } from '../mixins'
import { debounce, map } from 'lodash-es'
import { AgGridVue, agGridTheme, stickGridHeaderToPage, GridContext, isRtl } from './agGrid'
import MatrixRoster_QuestionEditor from './MatrixRoster.QuestionEditor'
import MatrixRoster_RosterTitle from './MatrixRoster.RosterTitle'
import MatrixRoster_QuestionTitle from './MatrixRoster.QuestionTitle'
import MatrixRoster_CategoricalSingle from './MatrixRoster.CategoricalSingle'

export default {
    name: 'MatrixRoster',
    mixins: [entityDetails],

    data() {
        return {
            defaultColDef: null,
            questionEditors: null,
            columnDefs: null,
            rowData: null,
            gridApi: null,
            columnApi: null,
            countOfInstances: 0,
            title: null,
            instructions: null,
            name: null,
        }
    },

    components: {
        AgGridVue,
        MatrixRoster_QuestionEditor,
        MatrixRoster_RosterTitle,
        MatrixRoster_QuestionTitle,
        MatrixRoster_CategoricalSingle,
    },

    beforeMount() {
        this.countOfInstances = this.$me.instances.length
        this.title = this.getTitle()
        this.instructions =
            this.$me.questions.length > 0
                ? this.$me.questions[0].instruction
                : null

        this.defaultColDef = {
            width: 180, // set every column width
            //height: 76,
            resizable: true,
            editable: false, // make every column editable
            autoHeight: true,
            wrapText: true,
        }

        this.name = this.$me.questions.length > 0 ? this.$me.questions[0].name : null

        this.initQuestionAsColumns()
        this.initQuestionsInRows()
    },

    watch: {
        ['$store.getters.scrollState']() {
            this.scroll()
        },
        ['$me.instances']() {
            this.initQuestionsInRows()
            if (this.countOfInstances != this.$me.instances.length) {
                this.countOfInstances = this.$me.instances.length
                this.setTableRosterHeight()
            }
        },
        ['$me.questions']() {
            this.instructions =
                this.$me.questions.length > 0
                    ? this.$me.questions[0].instruction
                    : null
            this.name = this.$me.questions.length > 0 ? this.$me.questions[0].name : null
            this.title = this.getTitle()
            this.initQuestionAsColumns()
        },
        ['$me.title']() {
            this.title = this.getTitle()
        },
        ['$config.inWebTesterMode']() {
            this.name = this.$me.questions.length > 0 ? this.$me.questions[0].name : null
        },
    },

    mounted() {
        this.scroll()
        this.stopStickingHeader = stickGridHeaderToPage(() => this.$refs.matrixRoster?.$el)
    },

    beforeUnmount() {
        this.stopStickingHeader?.()
    },

    computed: {
        gridOptions() {
            return {
                theme: agGridTheme,
                enableRtl: isRtl,
                suppressClickEdit: true,
                suppressCellFocus: true,
                suppressMovableColumns: true,
                context: new GridContext(this),
            }
        },
    },
    methods: {
        getTitle() {
            return (
                (this.$me.questions.length === 1
                    ? this.$me.questions[0].title
                    : this.$me.title) ?? ''
            )
        },

        initQuestionAsColumns() {
            var self = this
            var columnsFromQuestions = map(
                this.$me.questions,
                (question, key) => {
                    return {
                        headerName: question.title,
                        headerComponent: 'MatrixRoster_QuestionTitle',
                        headerComponentParams: {
                            //title: question.title,
                            instruction: question.instruction,
                            question: question,
                            attachmentImageLoadedCallback: () =>
                                self.attachmentImageLoaded(),
                        },
                        width: question.options.length * 180,
                        field: question.id,
                        cellRenderer: 'MatrixRoster_QuestionEditor',
                        cellRendererParams: {
                            id: question.id,
                            question: question,
                            value: question,
                        },
                        valueFormatter: () => '',
                        cellDataType: false,
                        //cellEditor: 'MatrixRoster_QuestionEditor',
                        //cellEditorParams: {
                        //    id: question.id,
                        //    value: question,
                        //},
                    }
                }
            )
            columnsFromQuestions.unshift({
                headerName: '', //this.$me.title,
                field: 'rosterTitle',
                minWidth: 180,
                maxWidth: 400,
                autoHeight: true,
                pinned: isRtl ? 'right' : 'left',
                editable: false,
                cellStyle: { minHeight: '40px' },
                cellRenderer: 'MatrixRoster_RosterTitle',
                cellRendererParams: {},
                valueFormatter: () => '',
                cellDataType: false,
            })
            this.columnDefs = columnsFromQuestions
        },

        initQuestionsInRows() {
            var self = this

            var rosterInstancesWithQuestionsAsRows = map(
                this.$me.instances,
                (instance, key) => {
                    var instanceAsRow = {
                        rosterVector: instance.rosterVector,
                        rosterTitle: {
                            rowIndex: key,
                        },
                    }
                    self.$me.questions.forEach((question) => {
                        var questionIdentity =
                            question.id + instance.rosterVector
                        const optionsByValue = question.randomizeAnswerOptions
                            ? new Map(question.options.map(option => [option.value, option]))
                            : null
                        instanceAsRow[question.id] = {
                            identity: questionIdentity,
                            type: question.entityType,
                            options: instance.randomizedOptions?.[question.id]?.map(value => optionsByValue.get(value)),
                        }
                    })

                    return instanceAsRow
                }
            )
            this.rowData = rosterInstancesWithQuestionsAsRows
        },

        onGridReady(params) {
            this.gridApi = params.api
            this.columnApi = params.columnApi

            this.autosizeHeaders(params)
            this.setTableRosterHeight()
        },

        autosizeHeaders(event) {
            if (
                this.gridApi &&
                event &&
                (event === true || event.finished !== false)
            ) {
                const self = this
                const MIN_HEIGHT = 16
                this.gridApi.setGridOption('headerHeight', MIN_HEIGHT)
                const headerCells = $(this.$refs.matrixRoster.$el).find(
                    '.ag-header-cell-label'
                )
                let minHeight = MIN_HEIGHT
                for (let index = 0; index < headerCells.length; index++) {
                    const cell = headerCells[index]
                    minHeight = Math.max(minHeight, cell.scrollHeight)
                }

                // set header height to calculated height + padding (top: 8px, bottom: 8px)
                this.gridApi.setGridOption('headerHeight', minHeight)
            }
        },

        autosizeRosterTitleColumn(event) {
            // the width is bounded by minWidth/maxWidth of the column, longer titles wrap
            event.api.autoSizeColumns(['rosterTitle'], true)
        },

        setTableRosterHeight() {
            if (this.$refs.tableRoster != undefined) {
                if (this.$me.instances.length > 30) {
                    this.gridApi.setGridOption('domLayout', 'normal')
                    this.$refs.matrixRoster.$el.style.height = '1536px'
                } else {
                    this.gridApi.setGridOption('domLayout', 'autoHeight')
                    this.$refs.matrixRoster.$el.style.height = ''
                }
            }
        },

        doScroll: debounce(function () {
            if (this.$store.getters.scrollState == '#' + this.id) {
                const navbarHeight = document.querySelector('.navbar-fixed-top')?.offsetHeight || 0
                window.scroll({ top: this.$el.offsetTop - navbarHeight, behavior: 'smooth' })
                this.$store.dispatch('resetScroll')
            }
        }, 200),

        scroll() {
            if (this.$store && this.$store.state.route.hash === '#' + this.id) {
                this.doScroll()
            }
        },

        attachmentImageLoaded() {
            this.autosizeHeaders(true)
            this.setTableRosterHeight()
        },
    },
}
</script>
