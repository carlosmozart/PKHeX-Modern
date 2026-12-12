// Versões em inglês, espanhol e chinês da página /pkhex/, montadas no Worker (12/12/2026).
// Antes o HTML vinha sempre em português com a canônica em /pkhex/, e o script trocava o texto no navegador: o Search
// Console mostrava /pkhex/?lang=es como página à parte, com a canônica apontando para a versão em português. O Google
// pede que cada versão de idioma tenha a própria canônica e que o hreflang aponte para canônicas
// (https://developers.google.com/search/docs/specialty/international/localized-versions).
// Os textos vêm dos mesmos dicionários EN, ES e ZH do script de docs/index.html (chaves data-i18n e data-i18n-content),
// então a página continua tendo uma fonte só. /pkhex/ e ?lang=pt ficam como estão.
// Teste: node Tools/Site/idiomas_test.mjs (lê o docs/index.html e confere os dicionários).
export const RAW = 'https://raw.githubusercontent.com/carlosmozart/PKHeX-Modern/modern-ui/PKHeX.Modern/docs/';

// ?lang= -> dicionário do script, <html lang>, og:locale, pasta das capturas e idioma da página Sobre da wiki.
export const IDIOMAS = {
    en: { dic: 'EN', html: 'en', og: 'en_US', capturas: 'en/', sobre: 'en' },
    es: { dic: 'ES', html: 'es', og: 'es_ES', capturas: 'es/', sobre: 'en' },
    zh: { dic: 'ZH', html: 'zh-Hans', og: 'zh_CN', capturas: 'zh-Hans/', sobre: 'en' },
};

// Lê um dicionário do script da página (`const EN = { ... };`): é JSON a menos da vírgula final.
export function dicionario(html, nome) {
    const m = html.match(new RegExp(`const ${nome} = (\\{[\\s\\S]*?\\n  \\});`));
    if (!m) return null;
    try { return JSON.parse(m[1].replace(/,\s*\}$/, '}')); } catch { return null; }
}

// Mesma regra do script da página: as capturas têm uma pasta por idioma, menos english.png e social.png.
export function capturaNoIdioma(endereco, idioma) {
    const nome = endereco.slice(RAW.length).replace(/^(en|es|zh-Hans)\//, '');
    return RAW + (nome === 'english.png' || nome === 'social.png' ? '' : idioma.capturas) + nome;
}

// O que o HTMLRewriter faz em cada seletor, separado para o teste conferir sem o runtime do Worker.
// `el` segue a interface de Element do HTMLRewriter (getAttribute, setAttribute, setInnerContent).
export function regras(dic, chave, endereco) {
    const idioma = IDIOMAS[chave];
    return [
        ['html', (el) => { el.setAttribute('lang', idioma.html); el.setAttribute('data-idioma-servidor', chave); }],
        ['[data-i18n]', (el) => { const k = el.getAttribute('data-i18n'); if (k in dic) el.setInnerContent(dic[k], { html: true }); }],
        ['[data-i18n-content]', (el) => { const k = el.getAttribute('data-i18n-content'); if (k in dic) el.setAttribute('content', dic[k]); }],
        ['link[rel="canonical"]', (el) => el.setAttribute('href', endereco)],
        ['meta[property="og:url"]', (el) => el.setAttribute('content', endereco)],
        ['meta[property="og:locale"]', (el) => el.setAttribute('content', idioma.og)],
        // O alternativo igual ao idioma da página vira o português, que deixou de ser o principal.
        ['meta[property="og:locale:alternate"]', (el) => { if (el.getAttribute('content') === idioma.og) el.setAttribute('content', 'pt_BR'); }],
        [`img[src^="${RAW}"]`, (el) => el.setAttribute('src', capturaNoIdioma(el.getAttribute('src'), idioma))],
        [`a[href^="${RAW}"]`, (el) => el.setAttribute('href', capturaNoIdioma(el.getAttribute('href'), idioma))],
        ['[data-agw]', (el) => el.setAttribute('href', `https://allgenwiki.com/sobre/?lang=${idioma.sobre}`)],
        ['[data-agw-img]', (el) => el.setAttribute('src', 'https://allgenwiki.com/sobre/img/en/pokedex.png')],
        ['.lang button', (el) => el.setAttribute('aria-pressed', String(el.getAttribute('data-lang') === chave))],
    ];
}
