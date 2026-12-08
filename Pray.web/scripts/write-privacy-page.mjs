import { readFile, writeFile } from 'node:fs/promises';

const escapeText = (value) => value.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');

export async function writePrivacyPage(outputPath) {
  const policy = JSON.parse(await readFile(new URL('../src/privacy-policy.json', import.meta.url), 'utf8'));
  const render = (language, direction) => {
    const content = policy[language];
    return `<article id="${language}" lang="${language}" dir="${direction}">
      <h2>${escapeText(content.title)}</h2>
      <p>${escapeText(content.intro)}</p>
      ${content.sections.map(({ heading, body }) => `<section><h3>${escapeText(heading)}</h3><p>${escapeText(body)}</p></section>`).join('\n      ')}
      <p>${escapeText(content.contact)} <a href="mailto:${escapeText(policy.email)}"><bdi>${escapeText(policy.email)}</bdi></a></p>
      <p>${escapeText(content.updatedLabel)} <time datetime="${escapeText(policy.updated)}"><bdi>${escapeText(policy.updated)}</bdi></time></p>
    </article>`;
  };
  await writeFile(outputPath, `<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>Privacy policy | Within Prayer – Muslim Companion</title>
  <style>
    :root { color-scheme: light dark; font: 1.125rem/1.65 system-ui, sans-serif; }
    body { margin: 0; background: light-dark(#f5fbf9, #071b1c); color: light-dark(#122622, #eff9f5); }
    main { max-width: 46rem; margin-inline: auto; padding: 2rem 1rem; }
    article + article { margin-block-start: 3rem; padding-block-start: 1rem; border-block-start: 1px solid currentColor; }
    h1, h2, h3 { line-height: 1.3; }
    h3 { margin-block-end: .25rem; }
    p { margin-block-start: .25rem; }
    nav { display: flex; flex-wrap: wrap; gap: .75rem; }
    a { color: light-dark(#086456, #7aecd3); text-underline-offset: .15em; }
    nav a { display: inline-flex; align-items: center; min-height: 2.75rem; padding-inline: .5rem; }
  </style>
</head>
<body>
  <main>
    <h1>Within Prayer – Muslim Companion</h1>
    <nav aria-label="Policy languages">
      <a href="#en" lang="en">English</a>
      <a href="#ar" lang="ar">العربية</a>
    </nav>
    ${render('en', 'ltr')}
    ${render('ar', 'rtl')}
  </main>
</body>
</html>
`, 'utf8');
}
