import { test } from 'node:test'
import assert from 'node:assert/strict'
import { marked } from 'marked'
import { escape } from 'lodash-es'
import { renderMarkdownWithQuestionnaireTitle } from '../src/shared/markdown.js'

function render(text, title) {
    const renderer = new marked.Renderer()
    renderer.html = ({ text }) => escape(text)
    return renderMarkdownWithQuestionnaireTitle(text, title, {
        renderer,
        breaks: true
    })
}

test('substitutes both placeholders in links, images and their attributes', () => {
    const result = render(
        '[%SURVEYNAME%](https://example.org/%QUESTIONNAIRE% "%SURVEYNAME%") ![**%QUESTIONNAIRE%**](https://example.org/%SURVEYNAME% "%QUESTIONNAIRE%")',
        'Health 2026'
    )
    assert.match(result, /<a href="https:\/\/example.org\/Health%202026" title="Health 2026">Health 2026<\/a>/)
    assert.match(result, /<img src="https:\/\/example.org\/Health%202026" alt="Health 2026" title="Health 2026">/)
})

test('inserts titles literally in text, code and escaped HTML without changing authored Markdown', () => {
    const result = render(
        '- **%SURVEYNAME%**\n- `Survey-2026 %QUESTIONNAIRE%`\n\n```\n%SURVEYNAME%\n```\n\n<span title="%SURVEYNAME%">',
        'Income $$ _<Health>_ &copy;'
    )
    assert.match(result, /<li><strong>Income \$\$ _&lt;Health&gt;_ &amp;copy;<\/strong><\/li>/)
    assert.match(result, /<code>Survey-2026 Income \$\$ _&lt;Health&gt;_ &amp;copy;<\/code>/)
    assert.match(result, /<pre><code>Income \$\$ _&lt;Health&gt;_ &amp;copy;\n<\/code><\/pre>/)
    assert.match(result, /&lt;span title=&quot;Income \$\$ _&lt;Health&gt;_ &amp;copy;&quot;&gt;/)
})

test('escapes title characters in attributes and does not expand placeholders inside titles', () => {
    const result = render(
        '[x](https://example.org/%SURVEYNAME% "%QUESTIONNAIRE%") ![%SURVEYNAME%](url)',
        '"%SURVEYNAME%<&'
    )
    assert.match(result, /href="https:\/\/example.org\/%22%25SURVEYNAME%25%3C%26"/)
    assert.match(result, /title="&quot;%SURVEYNAME%&lt;&amp;"/)
    assert.match(result, /alt="&quot;%SURVEYNAME%&lt;&amp;"/)
})

test('leaves authored Markdown intact and preserves line breaks', () => {
    const result = render('- First\n  Second\n- `Survey-2026`\n\n![**Survey-2026**](url)', '-')
    assert.match(result, /<li>First<br>Second<\/li>/)
    assert.match(result, /<li><code>Survey-2026<\/code><\/li>/)
    assert.match(result, /<img src="url" alt="Survey-2026">/)
})
