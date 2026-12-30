import { Link } from "react-router";
import { buttonClass, Logo, PageHead } from "../components/ui";

export function NotFound() {
  return <main className="mx-auto max-w-xl px-5 py-10"><Logo /><div className="py-20"><PageHead title="This page does not exist">The address may be wrong, or the page was deleted.</PageHead><Link to="/" className={buttonClass()}>Go to the start page</Link></div></main>;
}
