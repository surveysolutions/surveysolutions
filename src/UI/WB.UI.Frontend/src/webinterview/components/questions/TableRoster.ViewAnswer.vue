<template>
    <div :class="questionStyle"
        :id="`tr_view_${questionId}`">
        <span class="sr-only"
            v-if="question.isChangedSinceReject">{{ $t('WebInterviewUI.AnswerChangedSinceLastRejection') }}</span>
        <popover v-if="!question.isDisabled && (question.validity.messages.length > 0 || question.validity.warnings.length > 0)"
            class="table-roster-marker-tooltip"
            trigger="hover-focus"
            :placement="popoverPlacement"
            append-to="body"
            :enable="true">
            <span class="table-roster-marker-trigger"
                tabindex="0"></span>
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
        <a class="cell-content has-tooltip"
            v-if="!question.isDisabled"
            type="primary"
            data-role="trigger">
            <bdi v-if="isNumeric"
                dir="ltr">
                {{ question.useFormatting ? formattedAnswer : question.answer }}
            </bdi>
            <span v-else>{{ question.answer }}</span>
        </a>
        <wb-progress :visible="isFetchInProgress" />
    </div>
</template>

<script lang="js">
import { getNumberLocale } from './question_helpers'

export default {
    name: 'TableRoster_ViewAnswer',

    data() {
        return {
            popoverPlacement: typeof document !== 'undefined' && document.documentElement.dir === 'rtl' ? 'bottom' : 'top',
            questionId: null,
            questionType: null,
            question: null,
            lastUpdate: null,
        }
    },
    watch: {
        ['$watchedQuestion'](watchedQuestion) {
            if (watchedQuestion.updatedAt != this.lastUpdate) {
                this.question = watchedQuestion
                this.cacheQuestionData()
            }
        },
    },
    computed: {
        isNumeric() {
            return this.questionType === 'Integer' || this.questionType === 'Double'
        },
        $watchedQuestion() {
            return this.$store.state.webinterview.entityDetails[this.questionId]
        },
        questionStyle() {
            return [{
                'disabled-element': this.question.isDisabled,
                'has-error': !this.question.isDisabled && !this.question.validity.isValid,
                'has-warnings': !this.question.isDisabled && this.question.validity.warnings.length > 0,
                'not-applicable': this.question.isLocked,
                'syncing': this.isFetchInProgress,
                'changed-since-reject': this.question.isChangedSinceReject === true,
            }, 'cell-unit']
        },
        doesExistValidationMessage() {
            const validity = this.question.validity
            if (validity.messages && validity.messages.length > 0)
                return true
            if (validity.warnings && validity.warnings.length > 0)
                return true
            return false
        },
        isFetchInProgress() {
            const result = this.$store.state.webinterview.fetch.state[this.questionId]
            return result
        },
        formattedAnswer() {
            if (this.question)
                return this.formatNumber(this.question.answer)
            return ''
        },
    },
    methods: {
        cacheQuestionData() {
            this.lastUpdate = this.question.updatedAt
        },
        formatNumber(value) {
            if (value == null || value == undefined || Number.isNaN(value))
                return ''

            return value.toLocaleString(getNumberLocale(), { style: 'decimal', maximumFractionDigits: 15, minimumFractionDigits: 0 })
        },
    },
    created() {
        this.questionId = this.params.value.identity
        this.questionType = this.params.value.type
        this.question = this.$watchedQuestion
        this.cacheQuestionData()
    },
}
</script>
