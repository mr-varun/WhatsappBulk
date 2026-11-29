'use strict';
const fs = require('fs');
const path = require('path');
const { DATA } = require('./config');

const FILE = path.join(DATA, 'connector.log');
function log(...a) {
    const line = new Date().toISOString().replace('T', ' ').slice(0, 19) + '  ' + a.map(x => (x instanceof Error ? x.message : typeof x === 'string' ? x : JSON.stringify(x))).join(' ');
    console.log(line);
    try {
        if (fs.existsSync(FILE) && fs.statSync(FILE).size > 2 * 1024 * 1024) fs.renameSync(FILE, FILE + '.old');
        fs.appendFileSync(FILE, line + '\n');
    } catch (e) { /* logging must never crash the connector */ }
}
module.exports = { log, FILE };
