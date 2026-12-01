// Block types that exist and still work in a song but are not offered in the block lists (the add-block menu, the library, the connect menu).
// One rule for every picker: an instrument template that is configured through a parameter named "plugin" (it names a program installed on the computer, which the
// browser cannot run). The rule reads the template itself, so no type name is written here. @ample:library

/** True for a template that the pickers do not offer. */
export function isHiddenTemplate(template) {
  return template?.category === 'Instruments' && (template.parameters || []).some((p) => p.name === 'plugin' && p.kind === 'text');
}

/** The templates the pickers show: the same list without the hidden ones (the full list stays in S.tpl, so songs that use a hidden type still load and work). */
export const offeredTemplates = (templates) => (templates || []).filter((t) => !isHiddenTemplate(t));
