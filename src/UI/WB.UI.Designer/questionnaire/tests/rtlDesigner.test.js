import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

const read = path => readFileSync(new URL(path, import.meta.url), 'utf8');

test('RTL expression editor content uses Ace line direction without changing its layout coordinate system', () => {
    const component = read('../src/views/App/components/ExpressionEditor.vue');
    const rtlStyles = read('../content/rtl.less');

    assert.match(component, /ref="editorHolder"[^>]*dir="ltr"/);
    assert.match(component, /editor\.setOption\('rtlText', true\)/);
    assert.match(rtlStyles, /\.ace_editor\s*\{[^}]*direction:\s*ltr;/s);
    assert.doesNotMatch(rtlStyles, /\[dir=["']rtl["']\]\s*>\s*\.ace_editor/);
});

test('Designer login identifier is explicitly LTR', () => {
    const login = read('../../Areas/Identity/Pages/Account/Login.cshtml');

    assert.match(login, /asp-for="Input\.Email"\s+dir="ltr"/);
});

test('Arabic empty-section hints do not name physical screen sides', () => {
    const resources = read('../../Resources/QuestionnaireEditor.ar.resx');
    const valueFor = key => resources.match(
        new RegExp(`<data name="${key}"[\\s\\S]*?<value>([\\s\\S]*?)<\\/value>`)
    )?.[1];
    const sectionPanelHint = valueFor('EmptySectionLine3');
    const settingsHint = valueFor('EmptySectionLine5');

    assert.ok(sectionPanelHint?.includes('{{-panel}}'));
    assert.ok(settingsHint?.includes('{{-settingsBtn}}'));
    assert.doesNotMatch(sectionPanelHint, /اليسرى/);
    assert.doesNotMatch(settingsHint, /الزاوية العلوية اليمنى/);
});
