// Teste das versões traduzidas da página /pkhex/ (idiomas.js): node Tools/Site/idiomas_test.mjs
// Confere que os dicionários EN, ES e ZH do script de docs/index.html se leem no Worker e cobrem todas as chaves.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { fileURLToPath } from 'node:url';
import { IDIOMAS, RAW, dicionario, capturaNoIdioma, regras } from './idiomas.js';

const html = fs.readFileSync(fileURLToPath(new URL('../../docs/index.html', import.meta.url)), 'utf8');
const chaves = new Set([
    ...[...html.matchAll(/data-i18n="([^"]+)"/g)].map((m) => m[1]),
    ...[...html.matchAll(/data-i18n-content="([^"]+)"/g)].map((m) => m[1]),
]);
assert.ok(chaves.has('meta.title') && chaves.has('meta.desc'), 'título e descrição precisam de chave');

for (const [chave, idioma] of Object.entries(IDIOMAS)) {
    const dic = dicionario(html, idioma.dic);
    assert.ok(dic, `${idioma.dic}: o dicionário não se lê como JSON (vírgula, aspas simples, comentário?)`);
    const faltam = [...chaves].filter((k) => !(k in dic));
    assert.deepEqual(faltam, [], `${idioma.dic}: chaves sem tradução`);
    for (const k of ['meta.title', 'meta.desc', 'meta.ogtitle', 'meta.ogdesc', 'meta.twdesc', 'meta.imgalt']) {
        assert.ok(!/<|>/.test(dic[k]), `${idioma.dic} ${k}: meta não leva HTML`);
    }
    // As regras do HTMLRewriter num elemento falso.
    const el = (atributos) => ({ a: { ...atributos }, getAttribute(n) { return this.a[n] ?? null; }, setAttribute(n, v) { this.a[n] = v; }, setInnerContent(v) { this.conteudo = v; } });
    const r = Object.fromEntries(regras(dic, chave, `https://allgenwiki.com/pkhex/?lang=${chave}`));
    const raiz = el({ lang: 'pt-BR' }); r.html(raiz);
    assert.equal(raiz.a.lang, idioma.html);
    const canonica = el({ rel: 'canonical', href: 'https://allgenwiki.com/pkhex/' }); r['link[rel="canonical"]'](canonica);
    assert.equal(canonica.a.href, `https://allgenwiki.com/pkhex/?lang=${chave}`);
    const titulo = el({ 'data-i18n': 'meta.title' }); r['[data-i18n]'](titulo);
    assert.equal(titulo.conteudo, dic['meta.title']);
    const desc = el({ 'data-i18n-content': 'meta.desc', content: 'pt' }); r['[data-i18n-content]'](desc);
    assert.equal(desc.a.content, dic['meta.desc']);
}
assert.equal(capturaNoIdioma(`${RAW}boxes.png`, IDIOMAS.zh), `${RAW}zh-Hans/boxes.png`);
assert.equal(capturaNoIdioma(`${RAW}english.png`, IDIOMAS.es), `${RAW}english.png`);
// O hreflang da página aponta para os endereços que o Worker traduz.
for (const chave of Object.keys(IDIOMAS)) assert.ok(html.includes(`href="https://allgenwiki.com/pkhex/?lang=${chave}"`), `falta o hreflang de ${chave}`);
console.log(`idiomas: OK (${chaves.size} chaves em ${Object.keys(IDIOMAS).length} idiomas)`);
