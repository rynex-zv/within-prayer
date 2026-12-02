import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {resolveInterfaceLabels} from '../src/lib/interfaceLabels.ts';
const bundles=Object.fromEntries(['en','ar','fr','es','tr'].map(l=>[l,JSON.parse(readFileSync(`../PrayAdFree/Resources/Raw/i18n/${l}.json`,'utf8'))]));
for(const [language,labels] of Object.entries(bundles)) {
  const missing=Object.keys(bundles.en).filter(key=>!labels[key]?.trim());
  assert.deepEqual(missing,[],`${language}: every interface key must ship in the update`);
  const shipped=resolveInterfaceLabels(language,bundles);
  assert.deepEqual(shipped,labels,`${language}: UI must use exactly the language file shipped in this update`);
  console.log(`PASS ${language}: all ${Object.keys(labels).length} labels come from the shipped frontend language file`);
}
assert.equal(resolveInterfaceLabels('ar-SY',bundles).homeScreen,bundles.ar.homeScreen);
