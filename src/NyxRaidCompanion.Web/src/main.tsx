import "./styles/theme.css";
import { render } from "preact";
import { App } from "./App";
import { appStore, getActiveLocale, syncDocumentLang } from "./state/store";

syncDocumentLang(getActiveLocale(appStore.getState()));
appStore.subscribe(() => {
  syncDocumentLang(getActiveLocale(appStore.getState()));
});

const mountPoint = document.getElementById("app");
if (mountPoint) {
  render(<App />, mountPoint);
}
