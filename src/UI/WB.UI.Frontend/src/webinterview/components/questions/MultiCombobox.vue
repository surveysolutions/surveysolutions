<template>
    <wb-question :question="$me"
        questionCssClassName="multiselect-question"
        :no-comments="noComments">
        <div class="question-unit">
            <div class="options-group">
                <div class="form-group"
                    v-for="(row) in this.selectedOptions"
                    :key="row.value">
                    <div class="field answered"
                        v-bind:class="{ 'unavailable-option locked-option': isProtected(row.value) }">
                        <div class="field-to-fill">
                            {{ row.title }}
                        </div>
                        <button type="submit"
                            class="btn btn-link btn-clear"
                            v-if="$me.acceptAnswer && !isProtected(row.value)"
                            tabindex="-1"
                            @click="confirmAndRemoveRow(row.value)"><span></span>
                        </button>
                        <div class="lock"></div>
                    </div>
                    <wb-attachment :attachmentName="row.attachmentName"
                        :interviewId="interviewId"
                        v-if="row.attachmentName" />
                </div>

                <div class="form-group"
                    v-if="(($me.acceptAnswer && !allAnswersGiven) || (!$me.acceptAnswer && !$me.isAnswered)) && this.selectedOptions.length < 200">
                    <div class="field"
                        :class="{ answered: $me.isAnswered }">
                        <wb-typeahead :disabled="!$me.acceptAnswer"
                            :questionId="$me.id"
                            @input="appendCompboboxItem"
                            :optionsSource="optionsSource"
                            :optionsCount="optionsCount"
                            :watermark="!$me.acceptAnswer && !$me.isAnswered ? $t('Details.NoAnswer') : null" />
                    </div>
                </div>
                <wb-lock />
            </div>
        </div>
        <div v-if="allAnswersGiven || this.selectedOptions.length >= 200"
            class="information-block text-info">
            <h6>{{ $t("WebInterviewUI.MaxAnswersCountSelected", { value: $me.maxSelectedAnswersCount ?? 200 }) }}</h6>
        </div>
    </wb-question>
</template>

<script lang="js">

import { entityDetails } from '../mixins'
//import Vue from 'vue'
import modal from '@/shared/modal'
import { find, map, includes, without, filter as loFilter } from 'lodash-es'
import { api } from '../../api/http'

export default {
    name: 'MultiComboboxQuestion',
    mixins: [entityDetails],
    props: ['noComments'],
    data() {
        return {
            selectedOption: null,
            optionsCount: 20,
        }
    },
    computed: {
        selectedOptions() {
            var self = this
            return map(self.$me.answer, (val) => {
                const option = find(self.$me.options, (opt) => { return opt.value === val })
                return {
                    title: option.title,
                    value: val,
                    attachmentName: option.attachmentName,
                }
            })
        },
        allAnswersGiven() {
            return this.$me.maxSelectedAnswersCount && this.$me.answer.length >= this.$me.maxSelectedAnswersCount
        },
    },
    methods: {
        isProtected(val) {
            return includes(this.$me.protectedAnswer, val)
        },
        appendCompboboxItem(newValue) {
            if (includes(this.$me.answer, newValue)) return

            let newAnswer = this.$me.answer.slice()
            newAnswer.push(newValue)
            this.$store.dispatch('answerMultiOptionQuestion', { answer: newAnswer, identity: this.$me.id })
        },
        optionsSource(filter) {
            const self = this
            const interviewId = this.$route.params.interviewId
            const excludedOptionIds = self.$me.answer
            const optionsPromise = api.post('getTopFilteredOptionsForQuestionWithExclude',
                interviewId,
                { id: this.$me.id, filter, count: this.optionsCount + 1, excludedOptionIds })
            return optionsPromise
                .then(options => {
                    return loFilter(options.data, (o) => {
                        return !includes(self.$me.answer, o.value)
                    })
                })
        },
        confirmAndRemoveRow(valueToRemove) {
            if (!includes(this.$me.answer, valueToRemove)) return

            const newAnswer = without(this.$me.answer, valueToRemove)

            if (this.$me.isRosterSize) {
                const confirmMessage = this.$t('WebInterviewUI.ConfirmRosterRemove')
                modal.confirm(confirmMessage, result => {
                    if (result) {
                        this.$store.dispatch('answerMultiOptionQuestion', { answer: newAnswer, identity: this.$me.id })
                        return
                    }
                })
            }
            else {
                this.$store.dispatch('answerMultiOptionQuestion', { answer: newAnswer, identity: this.$me.id })
            }
        },
    },
}

</script>
