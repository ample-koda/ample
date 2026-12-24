// The element builder of the tracker editor. ui.js of the Studio has the same one, but that file belongs to the Studio page (its dialogs, its theme), and the tracker runs in Remix too.
/** Makes an element: properties, or attributes for aria-*, data-*, role and list. */
export function el(tag, props = {}, kids = []) {
  const element = document.createElement(tag);
  for (const [key, value] of Object.entries(props)) {
    if (/^(aria-|data-)/.test(key) || key === 'role' || key === 'list') { if (value !== undefined && value !== null) element.setAttribute(key, String(value)); } else element[key] = value;
  }
  element.append(...kids);
  return element;
}

/** A small screen, or a finger on a narrow one. */
export const small = () => innerWidth <= 700 || (matchMedia('(pointer: coarse)').matches && innerWidth <= 900);
