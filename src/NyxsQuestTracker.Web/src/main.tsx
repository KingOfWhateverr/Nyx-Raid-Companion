import "./styles/theme.css";
import { render } from "preact";
import { App } from "./App";

const mountPoint = document.getElementById("app");
if (mountPoint) {
  render(<App />, mountPoint);
}
