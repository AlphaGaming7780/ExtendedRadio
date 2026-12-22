import { ModuleRegistryExtend } from "cs2/modding";
import { RadioStation, radio } from "cs2/bindings";
import { bindLocalValue, trigger, useValue } from "cs2/api";
import { FOCUS_DISABLED } from "cs2/input";
import { useLocalization } from "cs2/l10n";
import { Scrollable, Tooltip } from "cs2/ui";
import { UISound } from "@game-ui/common/data-binding/audio-bindings";
import { Button } from "@game-ui/common/input/button/button";
import { IconButton } from "@game-ui/common/input/button/icon-button";
import { RoundHighlightButtonSCSS } from "@game-ui/common/input/button/themes/round-highlight-button.module.scss";
import { TextInput } from "@game-ui/common/input/text/text-input";
import { handleTextInputShortcuts } from "@game-ui/common/input/text/text-input-shortcuts";
import { StationsMenuSCSS } from "@game-ui/game/components/radio/radio-panel/stations-menu/stations-menu.module.scss";
import classNames from "classnames";
import { ReactElement, ReactNode, cloneElement, isValidElement, useEffect, useRef } from "react";
import { liveNetworkName, resume, sourceOf, stations$ as liveStations$ } from "./LiveNetwork";
import { NetworkList } from "./NetworkList";
import SearchSCSS from "./Styles/RadioSearch.module.scss";
import ExtendedStationsMenuSCSS from "./Styles/StationsMenu.module.scss";

/** The searched text, null when the search is closed. */
export const search$ = bindLocalValue<string | null>(null);

/** Adds the search to the header of the radio panel. */
export const RadioPanelExtend: ModuleRegistryExtend = (Component: any) => {
	return (props) => {
		// A search left open would come back the next time.
		useEffect(() => () => search$.update(null), []);

		// The game doesn't have any option for the content of the header: change what the panel renders.
		return addToHeader(Component(props));
	};
}

/** Finds the panel, which can be inside other components. Nothing is changed if there is none. */
function addToHeader(element: ReactNode): any {
	if (!isValidElement<any>(element)) return element;
	const { header, children } = element.props;
	if (isValidElement<any>(header)) return cloneElement(element, { header: <SearchTitleBar titleBar={header} /> });
	return isValidElement(children) ? cloneElement(element, {}, addToHeader(children)) : element;
}

const SearchTitleBar = ({ titleBar }: { titleBar: ReactElement<any> }) => {
	const { translate } = useLocalization();
	const isOpen = useValue(search$) !== null;

	return cloneElement(titleBar, { className: classNames(titleBar.props.className, SearchSCSS.titleBar) }, <>
		<Tooltip tooltip={translate(`ExtendedRadio.RadioSearch[${isOpen ? "Close" : "Open"}]`)}>
			<IconButton
				tinted={true}
				focusKey={FOCUS_DISABLED}
				src="coui://extendedradio/resources/Search.svg"
				theme={RoundHighlightButtonSCSS}
				className={SearchSCSS.button}
				onSelect={() => search$.update(isOpen ? null : "")}
			/>
		</Tooltip>
		{isOpen ? <SearchField /> : titleBar.props.children}
	</>);
}

const SearchField = () => {
	const { translate } = useLocalization();
	const search = useValue(search$) ?? "";
	const field = useRef<HTMLDivElement>(null);

	function focus() {
		field.current?.querySelector("input")?.focus();
	}

	useEffect(focus, []);

	return <div ref={field} className={SearchSCSS.field}>
		<TextInput
			className={SearchSCSS.input}
			value={search}
			maxLength={60}
			placeholder={translate("Editor.SEARCH_PLACEHOLDER") ?? ""}
			onKeyDown={handleTextInputShortcuts}
			onChange={e => search$.update(e.target.value)}
		/>
		{search !== "" && <Tooltip tooltip={translate("Common.CLEAR_SEARCH_TOOLTIP")}>
			<IconButton
				tinted={true}
				focusKey={FOCUS_DISABLED}
				src="Media/Glyphs/Clear.svg"
				theme={RoundHighlightButtonSCSS}
				className={SearchSCSS.clear}
				onSelect={() => { search$.update(""); focus(); }}
			/>
		</Tooltip>}
	</div>
}

/** Without the case and the accents. */
function simplify(text: string) {
	return text.normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase();
}

/** Replaces the stations menu of the game: the stations of all the networks that have every searched word. */
export const SearchResults = ({ className }: { className?: string }) => {
	const { translate } = useLocalization();
	const words = simplify(useValue(search$) ?? "").split(/\s+/).filter(word => word !== "");
	const networks = useValue(radio.networks$);
	const stations = useValue(radio.stations$);
	const liveStations = useValue(liveStations$);
	const selectedStation = useValue(radio.selectedStation$);
	const isPaused = useValue(radio.paused$);

	const results = networks.flatMap(network => stations
		.filter(station => station.network === network.name)
		.flatMap(station => {
			const isLive = network.name === liveNetworkName;
			const liveStation = isLive ? liveStations.find(live => live.name === station.name) : undefined;
			// An empty live network has a hidden station.
			if (isLive && !liveStation) return [];
			const name = translateName(station);
			const info = [translateName(network), liveStation ? sourceOf(liveStation) : station.currentProgram?.name].filter(text => text).join(" · ");
			const text = simplify(`${name} ${info}`);
			return words.every(word => text.includes(word)) ? [{ station, name, info, isLive }] : [];
		}));

	function translateName(item: { name: string, nameId?: string | null }) {
		return (item.nameId && translate(item.nameId)) || item.name;
	}

	function select(station: RadioStation, isLive: boolean) {
		if (station.name !== selectedStation) trigger("radio", "selectStation", station.name);
		if (isLive) resume();
	}

	return <div className={classNames(StationsMenuSCSS.stationsMenu, className, ExtendedStationsMenuSCSS.stationsMenu)}>
		<NetworkList />
		<div>
			<Scrollable className={classNames(StationsMenuSCSS.stations, ExtendedStationsMenuSCSS.stations)}>
				{results.length === 0 && <div className={SearchSCSS.noResult}>{translate("ExtendedRadio.RadioSearch[NoResult]")}</div>}
				{results.map(({ station, name, info, isLive }) => {
					const selected = station.name === selectedStation;
					return <Button
						key={station.name}
						disableHint={true}
						selected={selected}
						selectSound={UISound.selectRadioStation}
						className={StationsMenuSCSS.stationItem}
						onSelect={selected && !(isLive && isPaused) ? undefined : () => select(station, isLive)}
					>
						<img src={station.icon} className={StationsMenuSCSS.icon} />
						<div className={StationsMenuSCSS.column}>
							<div className={StationsMenuSCSS.title}>{name}</div>
							<div className={StationsMenuSCSS.program}>{info}</div>
						</div>
					</Button>
				})}
			</Scrollable>
		</div>
	</div>
}
