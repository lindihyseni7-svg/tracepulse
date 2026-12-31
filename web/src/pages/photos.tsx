import cape from "../images/cape.webp";
import lifeboat from "../images/lifeboat.webp";
import lighthouse from "../images/lighthouse.webp";
import servers from "../images/servers.webp";
import { Footer, Logo, PageHead } from "../components/ui";

const photos = [
  { src: lighthouse, name: "Lighthouse (California)", by: "Durant Weston", at: "https://www.flickr.com/photos/westoneyes/17271661722" },
  { src: lifeboat, name: "Brixham Lifeboat", by: "SNappa2006", at: "https://www.flickr.com/photos/snappa2006/5646069083" },
  { src: cape, name: "Cabo da Roca", by: "yphnrh", at: "https://www.flickr.com/photos/36607230@N03/5990968696" },
  { src: servers, name: "HP Blade BL 460C G6", by: "Daryl Brennan", at: "https://www.flickr.com/photos/blue_rocketdog/18992036675" },
];

export function Photos() {
  return (
    <><main className="mx-auto max-w-5xl px-5 py-10"><Logo /><div className="pt-14"><PageHead title="Photos">All of them are shared under <a href="https://creativecommons.org/licenses/by/2.0/" className="underline underline-offset-4">CC BY 2.0</a>. They were cropped and made smaller, and some are darker here.</PageHead>
      <ul className="grid grid-cols-1 gap-6 sm:grid-cols-2">{photos.map((photo) => <li key={photo.at}><img src={photo.src} alt="" className="aspect-[3/2] w-full rounded-xl object-cover" /><p className="mt-2 text-sm"><a href={photo.at} className="font-semibold underline underline-offset-4">{photo.name}</a> by {photo.by}</p></li>)}</ul>
    </div></main><Footer /></>
  );
}
