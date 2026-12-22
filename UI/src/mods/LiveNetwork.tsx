import { prefab, radio } from "cs2/bindings";
import { bindLocalValue, bindValue, call, trigger, useValue } from "cs2/api";
import { useLocalization } from "cs2/l10n";
import { ConfirmationDialog, DialogStack, Scrollable } from "cs2/ui";
import { UISound } from "@game-ui/common/data-binding/audio-bindings";
import { Button } from "@game-ui/common/input/button/button";
import { DialogButtonSCSS } from "@game-ui/common/input/button/themes/dialog-button.module.scss";
import { TextInput } from "@game-ui/common/input/text/text-input";
import { handleTextInputShortcuts } from "@game-ui/common/input/text/text-input-shortcuts";
import { StationDetailSCSS } from "@game-ui/game/components/radio/radio-panel/station-detail/station-detail.module.scss";
import { StationsMenuSCSS } from "@game-ui/game/components/radio/radio-panel/stations-menu/stations-menu.module.scss";
import { TutorialTarget } from "@game-ui/game/components/tutorials/tutorial-target/tutorial-target";
import classNames from "classnames";
import { useContext, useEffect, useState } from "react";
import { NetworkList } from "./NetworkList";
import LiveSCSS from "./Styles/LiveNetwork.module.scss";
import ExtendedStationsMenuSCSS from "./Styles/StationsMenu.module.scss";
import ExtendedStationDetailSCSS from "./Styles/StationDetail.module.scss";

/** Same as LiveNetwork.kNetworkName in C#. */
export const liveNetworkName = "ExtendedRadio.Live";
const group = "extended_radio_live";

type WebStation = {
	name: string
	url: string
	/** Empty to show the domain of the URL. */
	description: string
	icon: string
	/** What the player typed, "icon" is the downloaded one. */
	iconUrl: string
	/** Empty if there is no problem. */
	iconError: string
}

type StreamState = {
	state: "none" | "testing" | "connecting" | "ok" | "error"
	/** A value of StreamError in C#. */
	error: string
	stationName: string
	genre: string
	title: string
	artist: string
	album: string
	format: string
}

const noStream: StreamState = { state: "none", error: "None", stationName: "", genre: "", title: "", artist: "", album: "", format: "" };

export const stations$ = bindValue<WebStation[]>(group, "stations", []);
const stream$ = bindValue<StreamState>(group, "stream", noStream);
const test$ = bindValue<StreamState>(group, "test", noStream);

/** The form is opened by the list, and shown by the panel next to it. */
const form$ = bindLocalValue<"closed" | "add" | "edit">("closed");

/** The texts are in embedded/Localization. The game uses the English one when a translation is missing. */
function useText() {
	const { translate } = useLocalization();
	return (key: string) => translate(`ExtendedRadio.WebRadio[${key}]`) ?? key;
}

/** The game keeps the pause when the station changes, and then nothing would play. */
export function resume() {
	if (radio.paused$.value) trigger("radio", "setPaused", false);
}

/** Replaces the stations menu of the game: "add" row, then the stations. */
export const LiveStationsMenu = ({ className }: { className?: string }) => {
	const text = useText();
	const stations = useValue(stations$);
	const selectedStation = useValue(radio.selectedStation$);
	const manualUITags = useValue(prefab.manualUITags$);
	const isPaused = useValue(radio.paused$);
	const form = useValue(form$);
	const isAdding = form === "add" || stations.length === 0;

	// A form left open would come back the next time.
	useEffect(() => () => form$.update("closed"), []);

	function select(name: string) {
		form$.update("closed");
		if (name !== selectedStation) trigger("radio", "selectStation", name);
		resume();
	}

	return <div className={classNames(StationsMenuSCSS.stationsMenu, className, ExtendedStationsMenuSCSS.stationsMenu)}>
		<NetworkList />
		<div>
			<TutorialTarget uiTag={manualUITags?.radioPanelStations}>
				<Scrollable className={classNames(StationsMenuSCSS.stations, ExtendedStationsMenuSCSS.stations)}>
					<Button
						disableHint={true}
						selected={isAdding}
						selectSound={UISound.selectRadioStation}
						className={StationsMenuSCSS.stationItem}
						onSelect={isAdding ? undefined : () => form$.update("add")}
					>
						<div className={classNames(StationsMenuSCSS.icon, LiveSCSS.addIcon)}><div className={LiveSCSS.addGlyph} style={{ maskImage: "url(Media/Glyphs/Plus.svg)" }} /></div>
						<div className={StationsMenuSCSS.column}>
							<div className={StationsMenuSCSS.title}>{text("Add")}</div>
						</div>
					</Button>
					{stations.map(station => {
						const selected = !isAdding && station.name === selectedStation;
						return <Button
							key={station.name}
							disableHint={true}
							selected={selected}
							selectSound={UISound.selectRadioStation}
							className={StationsMenuSCSS.stationItem}
							onSelect={selected ? (isPaused ? resume : undefined) : () => select(station.name)}
						>
							<img src={station.icon} className={StationsMenuSCSS.icon} />
							<div className={StationsMenuSCSS.column}>
								<div className={StationsMenuSCSS.title}>{station.name}</div>
								<div className={StationsMenuSCSS.program}>{sourceOf(station)}</div>
							</div>
						</Button>
					})}
				</Scrollable>
			</TutorialTarget>
		</div>
	</div>
}

/** Replaces the station detail of the game: the form, or what the station is playing. */
export const LiveStationDetail = ({ className }: { className?: string }) => {
	const stations = useValue(stations$);
	const selectedStation = useValue(radio.selectedStation$);
	const form = useValue(form$);
	const station = stations.find(s => s.name === selectedStation);

	return <div className={classNames(StationDetailSCSS.stationDetail, className, ExtendedStationDetailSCSS.stationDetail)}>
		{form === "add" || !station
			? <StationForm key="add" canCancel={stations.length > 0} />
			: form === "edit"
				? <StationForm key={station.name} station={station} canCancel={true} />
				: <StationInfo key={station.name} station={station} />}
	</div>
}

const Header = ({ name, title }: { name?: string, title: string }) =>
	<div className={StationDetailSCSS.header}>
		{name && <div className={StationDetailSCSS.stationName}>{name}</div>}
		<div className={StationDetailSCSS.sectionTitle}>{title}</div>
	</div>

const Row = ({ title, value }: { title: string, value: string }) =>
	value === "" ? null : <div className={StationDetailSCSS.programItem}>
		<div className={StationDetailSCSS.column}>
			<div className={StationDetailSCSS.title}>{title}</div>
			<div className={StationDetailSCSS.description}>{value}</div>
		</div>
	</div>

const StationInfo = ({ station }: { station: WebStation }) => {
	const text = useText();
	const stream = useValue(stream$);
	const isPaused = useValue(radio.paused$);
	const dialogs = useContext(DialogStack);

	// The dialog closes itself.
	function askRemove() {
		dialogs.showDialog(<ConfirmationDialog
			title={station.name}
			message={text("RemoveMessage")}
			confirm={text("Remove")}
			cancel={text("Cancel")}
			onConfirm={() => trigger(group, "remove", station.name)}
		/>);
	}

	return <>
		<Header name={station.name} title={text("OnAir")} />
		<Scrollable className={classNames(StationDetailSCSS.list, ExtendedStationDetailSCSS.list)}>
			{stream.state === "error" && <div className={classNames(LiveSCSS.message, LiveSCSS.error)}>{text(`Error.${stream.error}`)}</div>}
			{stream.state === "connecting" && <div className={LiveSCSS.message}>{text("Connecting")}</div>}
			{stream.state === "none" && <div className={LiveSCSS.message}>{text(isPaused ? "Paused" : "NotPlaying")}</div>}
			{stream.state === "ok" && <>
				<Row title={text("Title")} value={stream.title} />
				<Row title={text("Artist")} value={stream.artist} />
				<Row title={text("Album")} value={stream.album} />
				<Row title={text("Station")} value={stream.stationName} />
				<Row title={text("Genre")} value={stream.genre} />
				<Row title={text("Format")} value={stream.format} />
			</>}
			<Row title={text("Url")} value={station.url} />
			{station.iconError !== "" && <div className={classNames(LiveSCSS.message, LiveSCSS.error)}>{text(`Error.${station.iconError}`)}</div>}
		</Scrollable>
		<div className={LiveSCSS.buttons}>
			<Button className={classNames(DialogButtonSCSS.button, LiveSCSS.button)} onSelect={() => form$.update("edit")}>{text("Edit")}</Button>
			<Button className={classNames(DialogButtonSCSS.button, DialogButtonSCSS.negative, LiveSCSS.button)} onSelect={askRemove}>{text("Remove")}</Button>
		</div>
	</>
}

/** Adds a station, or edits the given one. */
const StationForm = ({ station, canCancel }: { station?: WebStation, canCancel: boolean }) => {
	const text = useText();
	const test = useValue(test$);
	const [name, setName] = useState(station?.name ?? "");
	const [url, setUrl] = useState(station?.url ?? "");
	const [icon, setIcon] = useState(station?.iconUrl ?? "");
	// Null until the player changes it: it is then the domain of the URL.
	const [ownDescription, setOwnDescription] = useState(station?.description || null);
	const description = ownDescription ?? domainOf(url);
	const [error, setError] = useState("");

	useEffect(() => {
		trigger(group, "cancelTest");
		return () => trigger(group, "cancelTest");
	}, []);

	function changeUrl(value: string) {
		setUrl(value);
		setError("");
		// The result was for the previous URL.
		if (test.state !== "none") trigger(group, "cancelTest");
	}

	async function save() {
		const result = station
			? await call<string>(group, "edit", station.name, name, url, icon, description)
			: await call<string>(group, "add", name, url, icon, description);
		if (result !== "") {
			setError(result);
			return;
		}
		form$.update("closed");
		// A new station is selected right away.
		if (!station) resume();
	}

	const isUrlEmpty = url.trim() === "";
	return <>
		<Header name={station?.name} title={text(station ? "Edit" : "Add")} />
		<Scrollable className={classNames(StationDetailSCSS.list, ExtendedStationDetailSCSS.list)}>
			<div className={LiveSCSS.field}>
				<div className={StationDetailSCSS.title}>{text("Name")}</div>
				<TextInput className={LiveSCSS.input} onKeyDown={handleTextInputShortcuts} value={name} maxLength={60} vkTitle={text("Name")} onChange={e => { setName(e.target.value); setError(""); }} />
			</div>
			<div className={LiveSCSS.field}>
				<div className={StationDetailSCSS.title}>{text("Url")}</div>
				<TextInput className={LiveSCSS.input} onKeyDown={handleTextInputShortcuts} value={url} maxLength={500} vkTitle={text("Url")} selectAllOnFocus={true} onChange={e => changeUrl(e.target.value)} />
				<div className={LiveSCSS.hint}>{text("UrlHint")}</div>
			</div>
			<div className={LiveSCSS.field}>
				<div className={StationDetailSCSS.title}>{text("Description")}</div>
				<TextInput className={LiveSCSS.input} onKeyDown={handleTextInputShortcuts} value={description} maxLength={60} vkTitle={text("Description")} selectAllOnFocus={true} onChange={e => { setOwnDescription(e.target.value); setError(""); }} />
				<div className={LiveSCSS.hint}>{text("DescriptionHint")}</div>
			</div>
			<div className={LiveSCSS.field}>
				<div className={StationDetailSCSS.title}>{text("Icon")}</div>
				<TextInput className={LiveSCSS.input} onKeyDown={handleTextInputShortcuts} value={icon} maxLength={500} vkTitle={text("Icon")} selectAllOnFocus={true} onChange={e => { setIcon(e.target.value); setError(""); }} />
				<div className={LiveSCSS.hint}>{text("IconHint")}</div>
			</div>
			{error !== "" && <div className={classNames(LiveSCSS.message, LiveSCSS.error)}>{text(`Error.${error}`)}</div>}
			{error === "" && test.state === "testing" && <div className={LiveSCSS.message}>{text("Connecting")}</div>}
			{error === "" && test.state === "error" && <div className={classNames(LiveSCSS.message, LiveSCSS.error)}>{text(`Error.${test.error}`)}</div>}
			{error === "" && test.state === "ok" && <>
				<div className={classNames(LiveSCSS.message, LiveSCSS.success)}>{text("TestOk")}</div>
				<Row title={text("Station")} value={test.stationName} />
				<Row title={text("Format")} value={test.format} />
			</>}
		</Scrollable>
		<div className={LiveSCSS.buttons}>
			<Button className={classNames(DialogButtonSCSS.button, DialogButtonSCSS.blue, LiveSCSS.button)} disabled={isUrlEmpty || test.state === "testing"} onSelect={() => { setError(""); trigger(group, "test", url); }}>{text("Test")}</Button>
			<Button className={classNames(DialogButtonSCSS.button, LiveSCSS.button)} disabled={isUrlEmpty || name.trim() === ""} onSelect={save}>{text(station ? "Save" : "AddButton")}</Button>
			{canCancel && <Button className={classNames(DialogButtonSCSS.button, DialogButtonSCSS.negative, LiveSCSS.button)} onSelect={() => form$.update("closed")}>{text("Cancel")}</Button>}
		</div>
	</>
}

/** The line under the name. */
export function sourceOf(station: WebStation) {
	return station.description || domainOf(station.url);
}

/** "https://radio.com:8000/live.mp3" -> "radio.com". The player can also omit "https://". */
function domainOf(url: string) {
	return url.trim().replace(/^[a-z]+:\/\//i, "").split(/[/?#]/)[0].replace(/:\d*$/, "");
}
