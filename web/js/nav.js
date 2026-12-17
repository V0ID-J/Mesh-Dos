// Lets every module move between pages without importing app.js (which imports them).
let n = null;
export function setNavigator(x) { n = x; }
export const go = (page, params) => n.go(page, params);
export const openConnectPanel = () => n.openConnect();
export const leaving = () => n.leaving();
