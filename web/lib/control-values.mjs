// Copying a value from one control to another (the menu of a control). Pure; the Studio has the same rule in ControlMenu.cs.

/** The text of a copied value: "-6 dB", "0.7". */
export const copiedValue = ({ value, unit }) => `${Number(Number(value).toFixed(4))}${unit ? ` ${unit}` : ''}`;
/** Whether a copied value means the same on a control with this unit: 40 % is no 40 Hz. A value without a unit fits a control without one. */
export const pasteable = (copied, unit) => Boolean(copied) && Number.isFinite(copied.value) && (copied.unit || '') === (unit || '');
