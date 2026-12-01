<template>
    <div :class="{ 'pseudo-form-control': focusable === 'true' }" ref="editorHolder" aceEditor
        :dir="editorDirection">
        <v-ace-editor ref="editor" v-model:value="editorValue" @init="editorInit" theme="github"
            :lang="mode !== 'substitutions' ? 'csharp' : 'text'" :options="{
        minLines: 1,
        maxLines: 300,
        fontSize: 16,
        highlightActiveLine: false,
        indentedSoftWrap: false,
        printMargin: mode !== 'substitutions',
        showLineNumbers: false,
        showGutter: false,
        useWorker: true,
        wrap: true,
        placeholder: this.placeholder,
    }" />
    </div>
</template>

<script>
import { VAceEditor } from 'vue3-ace-editor';

import themeGithubUrl from 'ace-builds/src-noconflict/theme-github?url';
import modeCsharpUrl from 'ace-builds/src-noconflict/mode-csharp?url';
import tools from 'ace-builds/src-noconflict/ext-language_tools?url';
import rtlUrl from 'ace-builds/src-noconflict/ext-rtl?url';

ace.config.setModuleUrl('ace/theme/github', themeGithubUrl);
ace.config.setModuleUrl('ace/mode/csharp', modeCsharpUrl);
ace.config.setModuleUrl('ace/ext/language_tools', tools);
ace.config.setModuleUrl('ace/ext/rtl', rtlUrl);

import { setCompleters } from 'ace-builds/src-noconflict/ext-language_tools';
import _ from 'lodash'
import { useTreeStore } from '../../../stores/tree';
import { getTextDirection } from '../../../plugins/uiLocale';

export default {
    name: 'ExpressionEditor',
    components: { VAceEditor },
    emits: ['update:modelValue'],
    props: {
        modelValue: { type: String, required: true },
        mode: { type: String, default: 'substitutions' },
        focusable: { type: String, default: 'true' },
        placeholder: { type: String, required: false, default: null },
        usePadding: { type: Boolean, required: false, default: true },
    },
    data() {
        return {};
    },
    setup() {
        const treeStore = useTreeStore();

        return {
            treeStore
        };
    },
    computed: {
        editorDirection() {
            return this.mode === 'expression' ? 'ltr' : getTextDirection(this.modelValue);
        },
        editorValue: {
            get() {
                return this.modelValue;
            },
            set(newValue) {
                this.$emit('update:modelValue', newValue);
            }
        }
    },
    mounted() {
        this.$emitter.on('variablesRecalculated', this.variablesRecalculated);
    },
    unmounted() {
        this.$emitter.off('variablesRecalculated', this.variablesRecalculated);
    },
    methods: {
        onModeChanged(e, session) {
            var self = this;
            if (session.$mode.$id !== 'ace/mode/csharp') return;

            var rules = session.$mode.$highlightRules.getRules();
            for (var stateName in rules) {
                if (Object.prototype.hasOwnProperty.call(rules, stateName)) {

                    var mapperRule = rules[stateName].find(function (rule) {
                        return rule.regex == '[a-zA-Z_$][a-zA-Z0-9_$]*\\b';
                    });
                    if (mapperRule == undefined || mapperRule == null)
                        continue;
                    else {
                        var lastUpdated = null;
                        var keywordMapper = null;

                        function getKeywordMapper(value) {
                            var variables = self.treeStore.getVariableNames;

                            if (lastUpdated !== variables.lastUpdated || keywordMapper === null) {
                                keywordMapper = session.$mode.$highlightRules.createKeywordMapper({
                                    "variable.language": "this|self",
                                    "support.variable": variables.getTokens(),
                                    "keyword": "abstract|event|new|struct|as|explicit|null|switch|base|extern|object|this|bool|false|operator|throw|break|finally|out|true|byte|fixed|override|try|case|float|params|typeof|catch|for|private|uint|char|foreach|protected|ulong|checked|goto|public|unchecked|class|if|readonly|unsafe|const|implicit|ref|ushort|continue|in|return|using|decimal|int|sbyte|virtual|default|interface|sealed|volatile|delegate|internal|short|void|do|is|sizeof|while|double|lock|stackalloc|else|long|static|enum|namespace|string|var|dynamic",
                                    "constant.language": "null|true|false"
                                }, "identifier");

                                lastUpdated = variables.lastUpdated;
                            }

                            return keywordMapper(value);
                        }

                        mapperRule.token = getKeywordMapper;
                        mapperRule.onMatch = getKeywordMapper;
                        mapperRule.regex = '[@a-zA-Z_$][a-zA-Z0-9_$]*\\b';
                    }
                }
            }

            session.$mode.$tokenizer = null;
            session.bgTokenizer.setTokenizer(session.$mode.getTokenizer());
            session.bgTokenizer.start(0);

            session.$mode.hasBeenUpdated = true;

            session.off("changeMode", this.onModeChanged);
        },
        editorInit(editor) {
            var self = this;
            var renderer = editor.renderer;

            if (this.usePadding == true)
                renderer.setPadding(12);
            else
                renderer.setPadding(0);

            editor.$blockScrolling = Infinity;

            editor.commands.bindKey("ctrl+f", null);
            editor.commands.bindKey("ctrl+h", null);
            editor.commands.bindKey("ctrl+b", null);
            editor.commands.bindKey("ctrl+s", null);

            editor.commands.bindKey("tab", null);
            editor.commands.bindKey("shift+tab", null);

            if (this.mode !== 'expression') {
                ace.config.loadModule('ace/ext/rtl', function () {
                    editor.setOption('rtlText', true);
                });
            }

            var session = editor.getSession();

            //extend text mode with substitutions
            //text is a default mode
            if (this.mode === 'substitutions') {
                var rules = session.$mode.$highlightRules.getRules();
                for (var stateName in rules) {
                    if (Object.prototype.hasOwnProperty.call(rules, stateName)) {
                        rules[stateName].unshift({
                            token: 'support.variable',
                            regex: '\%[a-zA-Z][_a-zA-Z0-9]{0,31}\%'
                        });
                    }
                }

                session.$mode.$tokenizer = null;
                session.bgTokenizer.setTokenizer(session.$mode.getTokenizer());
                session.bgTokenizer.start(0);
            }
            else if (self.mode !== 'substitutions') {

                //do not subscribe if it's already updated
                if (!session.$mode.hasBeenUpdated)
                    session.on("changeMode", this.onModeChanged);

                //TODO: for linked add "@current"
                ace.config.loadModule('ace/ext/language_tools', function () {
                    var variablesCompletor =
                    {
                        getCompletions: function (editor, session, pos, prefix, callback) {
                            var variables = self.treeStore.getVariableNames.getCompletions();
                            callback(null, variables);
                        },

                        identifierRegexps: [/[@a-zA-Z_0-9\$\-\u00A2-\uFFFF]/]
                    };

                    setCompleters([variablesCompletor]);

                    editor.setOptions({
                        enableBasicAutocompletion: true,
                        enableSnippets: false,
                        enableLiveAutocompletion: true
                    });
                });
            }

            var holderDiv = this.$refs.editorHolder;
            editor.on('focus', function () { holderDiv.classList.add('focused'); });
            editor.on('blur', function () { holderDiv.classList.remove('focused'); });
        },
        variablesRecalculated() {
            if (this.mode !== 'substitutions') {
                var session = this.$refs.editor._editor.getSession();
                if (session.$mode.hasBeenUpdated) {
                    session.$mode.$tokenizer = null;
                    session.bgTokenizer.setTokenizer(session.$mode.getTokenizer());
                    session.bgTokenizer.start(0);
                }
            }
        }
    }
};
</script>
