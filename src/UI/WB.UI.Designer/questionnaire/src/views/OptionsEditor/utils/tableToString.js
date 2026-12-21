const bidiIsolateControls = /[\u2066\u2067\u2068\u2069]/g;

export function convertToText(items, isCascading) {
    var stringifiedOptions = '';
    const options = [...items];

    return new Promise(resolve => {
        let maxLength = null;

        options.forEach(i => {
            if (i != null && i.title != null) {
                if (maxLength == null || i.title.length > maxLength)
                    maxLength = i.title.length;
            }
        });

        maxLength += 3;

        var chunk = 2000;
        var index = 0;

        function doChunk() {
            var cnt = chunk;

            while (cnt-- && index < options.length) {
                // process array[index] here
                const option = options[index];

                if (option != null && option != '') {
                    stringifiedOptions += (option.title || '') + '\u2066' +
                        Array(maxLength + 1 - (option.title || '').length).join('.');

                    if (isCascading)
                        stringifiedOptions +=
                            (option.parentValue === 0
                                ? '0'
                                : option.parentValue || '') + '/';
                    stringifiedOptions +=
                        option.value === 0 ? '0' : option.value || '';

                    stringifiedOptions += '\u2069';

                    if (
                        option.attachmentName != null &&
                        option.attachmentName != ''
                    ) {
                        stringifiedOptions += '...' + option.attachmentName;
                    }
                    stringifiedOptions += '\n';
                }

                ++index;
            }
            //resolve(stringifiedOptions.trim());
            if (index < options.length) {
                // set Timeout for async iteration
                setTimeout(doChunk, 90);
            }

            if (index >= options.length) {
                resolve(stringifiedOptions.trim());
            }
        }

        doChunk();
    });
}

export function convertToTable(stringified, isCascading) {
    const regex = isCascading
        ? /(.+?)(\.)+([-+]?\d+)\/([-+]?\d+)((\.\.\.)(.+?))?\s*$/
        : /(.+?)(\.)+([-+]?\d+)((\.\.\.)(.+?))?\s*$/;

    var optionsStringList = (stringified || '').replace(bidiIsolateControls, '').split('\n');
    optionsStringList = optionsStringList.filter(function(line) {
        return line.trim() != null && line.trim() != '';
    });

    var options = optionsStringList.map(function(item) {
        var matches = item.match(regex);
        if (!matches) {
            return {};
        }
        if (isCascading) {
            let attachmentC = matches.length > 6 ? matches[7] || null : null;
            if (matches.length > 3) {
                return {
                    value: matches[4] * 1,
                    parentValue: matches[3] * 1,
                    title: matches[1],
                    attachmentName: attachmentC
                };
            } else
                return {
                    value: matches[2] * 1,
                    title: matches[1],
                    parentValue: null,
                    attachmentName: attachmentC
                };
        } else {
            let attachment = matches.length > 5 ? matches[6] || null : null;
            return {
                value: matches[3] * 1,
                title: matches[1],
                parentValue: null,
                attachmentName: attachment
            };
        }
    });

    return options;
}

export function getValidationErrors(value, isCascading) {
    if (value == null || value === '') return [];
    var options = (value || '').replace(bidiIsolateControls, '').split(/\r\n|\r|\n/);

    const regex = isCascading
        ? /(.+?)(\.)+([-+]?\d+)\/([-+]?\d+)((\.\.\.)(.+?))?$/
        : /(.+?)(\.)+([-+]?\d+)((\.\.\.)(.+?))?$/;

    const diff = [];
    for (var i = 0; i < options.length; i++) {
        const option = options[i].trim();

        if (option == '' || option == '...') continue;

        if (regex.test(option) === false) {
            diff.push({
                lineNumber: i + 1,
                line: options[i]
            });
        }
    }

    return diff;
}

export function validateText(value, isCascading) {
    return getValidationErrors(value, isCascading)
        .map(error => `  ${error.lineNumber}: ${error.line}`);
}
