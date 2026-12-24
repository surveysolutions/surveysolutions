import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { test } from 'node:test'
import postcss from 'postcss'
import * as sass from 'sass'

const frontend = new URL('../../', import.meta.url)

test('question titles and instructions resolve their own text direction', () => {
    const title = readFileSync(fileURLToPath(new URL(
        'src/webinterview/components/questions/parts/Title.vue',
        frontend,
    )), 'utf8')
    const instructions = readFileSync(fileURLToPath(new URL(
        'src/webinterview/components/questions/parts/Instructions.vue',
        frontend,
    )), 'utf8')

    assert.match(title, /<span dir="auto"/)
    assert.match(instructions, /<div dir="auto"/)
})

test('answer option labels resolve their own text direction', () => {
    for (const component of [
        'CategoricalSingle.vue',
        'CategoricalMulti.vue',
        'LinkedSingle.vue',
        'Integer.vue',
    ]) {
        const source = readFileSync(fileURLToPath(new URL(
            `src/webinterview/components/questions/${component}`,
            frontend,
        )), 'utf8')
        assert.match(source, /<label dir="auto"[^>]*:/)
    }
})

test('HQ review question titles resolve their own text direction', () => {
    const overviewItem = readFileSync(fileURLToPath(new URL(
        'src/hqapp/Views/HQ/Interview/components/OverviewItem.vue',
        frontend,
    )), 'utf8')

    assert.match(overviewItem, /<span dir="auto" v-dompurify-html="item\.title"/)
})

test('RTL questionnaire content styles use plaintext bidi only for authored content', () => {
    const file = fileURLToPath(new URL('src/assets/css/_web-interview-rtl.scss', frontend))
    const css = sass.compile(file, {
        loadPaths: [fileURLToPath(new URL('src/assets/css', frontend))],
        logger: sass.Logger.silent,
    }).css
    const root = postcss.parse(css)
    let questionnaireRule = null

    root.walkRules(rule => {
        if (rule.selector.includes('.question-editor h5 > span')
            && rule.selector.includes('.information-block.instruction > div')) {
            questionnaireRule = rule
        }
    })

    assert.ok(questionnaireRule)
    assert.deepEqual(
        questionnaireRule.nodes
            .filter(node => node.type === 'decl')
            .map(node => [node.prop, node.value]),
        [
            ['unicode-bidi', 'plaintext'],
            ['text-align', '-webkit-match-parent'],
            ['text-align', 'match-parent'],
        ],
    )
    assert.ok(questionnaireRule.selector.includes('.overview-item .item-content > h4'))
    assert.ok(questionnaireRule.selector.includes('.overview-item .answer'))
})
