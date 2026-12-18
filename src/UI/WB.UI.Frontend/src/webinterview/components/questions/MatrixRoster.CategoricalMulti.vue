<template>
    <div :class="questionStyle"
        :id="`mr_view_${questionId}`">
        <span class="sr-only"
            v-if="question.isChangedSinceReject">{{ $t('WebInterviewUI.AnswerChangedSinceLastRejection') }}</span>
        <popover class="tooltip-wrapper"
            trigger="hover-focus"
            append-to="body"
            :enable="!question.isDisabled && (question.validity.messages.length > 0 || question.validity.warnings.length > 0)">
            <a class="cell-content has-tooltip"
                type="primary"
                data-role="trigger"></a>
            <template v-slot:popover>
                <div class="error-tooltip"
                    v-if="!question.validity.isValid || question.validity.errorMessage">
                    <h6 style="text-transform:uppercase;"
                        v-if="question.validity.errorMessage">
                        {{ $t("WebInterviewUI.AnswerWasNotSaved") + (question.validity.notSavedAnswerValue ? ': "' +
                            question.validity.notSavedAnswerValue + '"' : '') }}
                    </h6>
                    <template v-for="message in question.validity.messages"
                        :key="message">
                        <div v-dateTimeFormatting
                            v-dompurify-html="message"></div>
                    </template>
                </div>
                <div class="warning-tooltip"
                    v-else-if="question.validity.warnings.length > 0">
                    <template v-for="message in question.validity.warnings"
                        :key="message">
                        <div v-dateTimeFormatting
                            v-dompurify-html="message"></div>
                    </template>
                </div>
            </template>
        </popover>
        <div class="cell-bordered"
            style="align-items:center;width:180px !important;max-width:180px;"
            v-for="option in editorParams.value.options || editorParams.question.options"
            :key="$me.id + '_' + option.value"
            v-bind:class="{ 'd-flex': !editorParams.question.randomizeAnswerOptions, 'unavailable-option locked-option': isProtected(option.value) }">
            <div class="field"
                style="width:180px;">
                <input class="wb-checkbox"
                    type="checkbox"
                    :id="$me.id + '_' + option.value"
                    :name="$me.id"
                    :value="option.value"
                    v-model="answer"
                    @change="change"
                    v-disabledWhenUnchecked="{
                        maxAnswerReached: allAnswersGiven,
                        answerNotAllowed: disabled,
                        forceDisabled: isProtected(option.value)
                    }" />
                <label :for="$me.id + '_' + option.value"
                    style="padding-top:10px;padding-bottom: 10px;">
                    <span class="tick"></span>
                    <template v-if="editorParams.question.randomizeAnswerOptions">
                        {{ option.title }}
                    </template>
                </label>
            </div>
            <wb-attachment v-if="editorParams.question.randomizeAnswerOptions && option.attachmentName"
                :attachmentName="option.attachmentName"
                :interviewId="$route.params.interviewId" />
        </div>
    </div>
</template>

<script lang="js">
import { find, difference, join } from 'lodash-es'
import { entityDetails, tableCellEditor } from '../mixins'
import modal from '@/shared/modal'

export default {
    name: 'MatrixRoster_CategoricalMulti',
    mixins: [entityDetails, tableCellEditor],

    data() {
        return {
            showAllOptions: false,
            question: null,
            answer: [],
            lastUpdate: null,
            questionId: null,
        }
    },
    watch: {
        ['$watchedQuestion'](watchedQuestion) {
            if (watchedQuestion.updatedAt != this.lastUpdate) {
                this.question = watchedQuestion
                this.answer = watchedQuestion.answer
                this.cacheQuestionData()
            }
        },
    },
    computed: {
        $watchedQuestion() {
            return this.$store.state.webinterview.entityDetails[this.questionId]
        },

        disabled() {
            if (this.$me.isDisabled || this.$me.isLocked || !this.$me.acceptAnswer)
                return true
            return false
        },
        noOptions() {
            return this.$me.options == null || this.$me.options.length == 0
        },
        answeredOrAllOptions() {
            return this.$me.options
        },
        allAnswersGiven() {
            return this.$me.maxSelectedAnswersCount && this.$me.answer.length >= this.$me.maxSelectedAnswersCount
        },
        questionStyle() {
            return [{
                'disabled-element': this.question.isDisabled,
                'has-error': !this.question.isDisabled && !this.question.validity.isValid,
                'has-warnings': !this.question.isDisabled && this.question.validity.warnings.length > 0,
                'not-applicable': this.question.isLocked,
                'syncing': this.isFetchInProgress,
                'changed-since-reject': this.question.isChangedSinceReject === true,
            }, 'cell-unit', 'options-group', ' h-100', ' d-flex']
        },
    },
    methods: {
        cacheQuestionData() {
            this.lastUpdate = this.question.updatedAt
        },
        change() {
            this.sendAnswer(() => {
                this.answerMulti(this.answer)
            })
        },
        //questionId()  {
        //    return this.params.value.identity
        //},
        answerMulti(value) {
            if (!this.$me.isRosterSize) {
                this.$store.dispatch('answerMultiOptionQuestion', { answer: value, identity: this.$me.id })
                return
            }

            const currentAnswerCount = value.length
            const previousAnswersCount = this.$me.answer.length
            const isNeedRemoveRosters = currentAnswerCount < previousAnswersCount

            if (!isNeedRemoveRosters) {
                this.$store.dispatch('answerMultiOptionQuestion', { answer: value, identity: this.$me.id })
                return
            }

            const diff = difference(this.$me.answer, value)
            const rosterTitle = join(diff.map(v => {
                return find(this.answeredOrAllOptions, { value: v }).title
            }), ', ')

            const confirmMessage = this.$t('WebInterviewUI.Interview_Questions_RemoveRowFromRosterMessage', {
                rosterTitle,
            })

            modal.confirm(confirmMessage, result => {
                if (result) {
                    this.$store.dispatch('answerMultiOptionQuestion', { answer: value, identity: this.$me.id })
                    return
                } else {
                    this.fetch()
                    return
                }
            })
        },
        toggleOptions() {
            this.showAllOptions = !this.showAllOptions
        },
        isProtected(answerValue) {
            if (!this.$me.protectedAnswer) return false

            var answerIndex = this.$me.protectedAnswer.indexOf(answerValue)
            return answerIndex > -1
        },
        getAnswerOrder(answerValue) {
            var answerIndex = this.$me.answer.indexOf(answerValue)
            return answerIndex > -1 ? answerIndex + 1 : ''
        },
    },
    created() {
        this.questionId = this.editorParams.value.identity
        this.question = this.$watchedQuestion
        this.cacheQuestionData()
    },
    mounted() {
        this.answer = this.$me.answer
    },
}
</script>
