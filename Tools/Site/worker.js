// Worker da página de divulgação do PKHeX Modern em https://allgenwiki.com/pkhex/.
// Mesmo esquema da página /sobre/ da wiki (repositório allgenwiki-site):
//   /pkhex        301 para /pkhex/ (com a barra, caminhos relativos resolvem dentro da pasta)
//   /pkhex/...    sai do binding ASSETS (a pasta docs/), sem o prefixo
//   /pkhexxyz     não é desta página: segue para a wiki
//   /pkhex/?lang=en|es|zh   a página já traduzida, com a canônica do idioma (idiomas.js)
// Tudo o que este Worker responde leva os cabeçalhos de segurança da wiki.
import { IDIOMAS, dicionario, regras } from './idiomas.js';

const DOMINIO = 'allgenwiki.com';
const PREFIXO = '/pkhex';

// Os mesmos cabeçalhos de segurança da wiki (_headers do HoennKantoWiki).
const SEGURANCA = {
    'X-Content-Type-Options': 'nosniff',
    'Referrer-Policy': 'strict-origin-when-cross-origin',
    'X-Frame-Options': 'SAMEORIGIN',
    'Content-Security-Policy': "frame-ancestors 'self'",
    'Permissions-Policy': 'camera=(), microphone=(), geolocation=(), payment=(), usb=()',
};

function comSeguranca(resposta) {
    // Respostas de redirect e de fetch têm cabeçalhos imutáveis: copia antes.
    const nova = new Response(resposta.body, resposta);
    for (const [nome, valor] of Object.entries(SEGURANCA)) nova.headers.set(nome, valor);
    return nova;
}

async function paginaNoIdioma(resposta, chave) {
    if (resposta.status !== 200 || !(resposta.headers.get('content-type') || '').includes('text/html')) return resposta;
    const html = await resposta.text();
    const dic = dicionario(html, IDIOMAS[chave].dic);
    const cabecalhos = new Headers(resposta.headers);
    cabecalhos.delete('content-length');
    if (!dic) return new Response(html, { status: 200, headers: cabecalhos });
    // O arquivo é o mesmo nos quatro idiomas: a ETag ganha o idioma, para não confundir as versões.
    const etag = cabecalhos.get('etag');
    if (etag) cabecalhos.set('etag', etag.replace(/^(W\/)?"/, `W/"${chave}-`));
    const reescrita = new HTMLRewriter();
    for (const [seletor, fazer] of regras(dic, chave, `https://${DOMINIO}${PREFIXO}/?lang=${chave}`)) {
        reescrita.on(seletor, { element: fazer });
    }
    return reescrita.transform(new Response(html, { status: 200, headers: cabecalhos }));
}

export default {
    async fetch(request, env) {
        const url = new URL(request.url);
        if (url.pathname !== PREFIXO && !url.pathname.startsWith(`${PREFIXO}/`)) {
            return fetch(request);
        }
        if (url.pathname === PREFIXO) {
            return comSeguranca(Response.redirect(`https://${DOMINIO}${PREFIXO}/${url.search}`, 301));
        }
        url.pathname = url.pathname.slice(PREFIXO.length);
        const chave = url.searchParams.get('lang');
        if (url.pathname === '/' && Object.hasOwn(IDIOMAS, chave ?? '')) {
            // Sem If-None-Match: um 304 do arquivo não diz nada da versão traduzida.
            const pedido = new Request(url, { method: request.method, headers: { accept: request.headers.get('accept') || '*/*' } });
            return comSeguranca(await paginaNoIdioma(await env.ASSETS.fetch(pedido), chave));
        }
        return comSeguranca(await env.ASSETS.fetch(new Request(url, request)));
    },
};
