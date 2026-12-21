import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { convertToTable, convertToText, getValidationErrors } from '../src/views/OptionsEditor/utils/tableToString.js';

test('text-mode options preserve mixed-direction titles, codes and attachments', async () => {
    for (const cascading of [false, true]) {
        const options = [
            { title: 'مرحبا', value: 1, parentValue: cascading ? 5 : null, attachmentName: 'file.png' },
            { title: 'English', value: -2, parentValue: cascading ? 0 : null, attachmentName: null },
            { title: 'عربية English', value: 3, parentValue: cascading ? 7 : null, attachmentName: null },
        ];
        const text = await convertToText(options, cascading);
        assert.deepEqual(getValidationErrors(text, cascading), []);
        assert.deepEqual(convertToTable(text, cascading), options);
    }
});

test('text-mode option codes stay isolated from RTL titles and round-trip without bidi controls', async () => {
    const options = [
        'نعم Yes',
        'Yes نعم',
        '123 عربي بعد الأرقام',
        'Привет مرحبا',
        '你好 مرحبا',
        '(QA-017) مرحبا',
        'English only option',
    ].map((title, index) => ({
        title,
        value: index + 1,
        parentValue: null,
        attachmentName: null,
    }));

    const text = await convertToText(options, false);
    const lines = text.split('\n');
    assert.equal(lines.length, options.length);
    assert.ok(lines.every(line => /\u2066.+\u2069/.test(line)));
    assert.deepEqual(getValidationErrors(text, false), []);
    assert.deepEqual(convertToTable(text, false), options);
});

test('text-mode rows use independent bidi paragraphs without changing the editor direction', () => {
    const component = readFileSync(new URL('../src/views/OptionsEditor/components/OptionItemsAsStrings.vue', import.meta.url), 'utf8');
    const textarea = component.match(/<v-textarea\b[\s\S]*?>/)[0];
    const textareaStyles = component.match(/\.categories-strings__textarea :deep\(textarea\)\s*\{([^}]*)\}/)[1];
    assert.doesNotMatch(textarea, /\bv-content-direction\b|(?<![\w-]):?dir\s*=/);
    assert.match(textareaStyles, /unicode-bidi:\s*plaintext\s*;/);
    assert.match(textareaStyles, /text-align:\s*start\s*;/);
});
