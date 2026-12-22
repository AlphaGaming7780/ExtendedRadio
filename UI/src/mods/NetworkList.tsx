import { RadioNetwork, prefab, radio } from "cs2/bindings";
import { trigger, useValue } from "cs2/api";
import { useLocalization } from "cs2/l10n";
import { Tooltip } from "cs2/ui";
import { UISound } from "@game-ui/common/data-binding/audio-bindings";
import { TooltipLayout } from "@game-ui/common/tooltip/description-tooltip/description-tooltip";
import { IconButton } from "@game-ui/common/input/button/icon-button";
import { StationsMenuSCSS } from "@game-ui/game/components/radio/radio-panel/stations-menu/stations-menu.module.scss";
import { TutorialTarget } from "@game-ui/game/components/tutorials/tutorial-target/tutorial-target";
import classNames from "classnames";
import { search$ } from "./RadioSearch";
import ExtendedStationsMenuSCSS from "./Styles/StationsMenu.module.scss";

/**
 * Copy of the network item of the game, up to date with game 1.7.
 * The game doesn't export it: it is a local component of stations-menu.tsx, next to StationsMenu.
 */
const NetworkItem = ({ item, selected }: { item: RadioNetwork, selected: boolean }) => {
	const { translate } = useLocalization();
	const isSearching = !!useValue(search$)?.trim();
	const title = item.nameId ? translate(item.nameId) : item.name;
	const description = item.descriptionId ? translate(item.descriptionId) : item.description;

	/** The results of the search replace the stations of the network. */
	function select() {
		search$.update(null);
		if (!selected) trigger("radio", "selectNetwork", item.name);
	}

	return <Tooltip tooltip={<TooltipLayout title={title} description={description} />}>
		<IconButton
			disableHint={true}
			src={item.icon}
			selected={selected}
			selectSound={selected ? null : UISound.selectRadioNetwork}
			className={classNames(StationsMenuSCSS.networkItem, ExtendedStationsMenuSCSS.networkItem)}
			onSelect={selected && !isSearching ? undefined : select}
		/>
	</Tooltip>
}

/** The column of networks, for the networks that replace the stations menu of the game. */
export const NetworkList = () => {
	const networks = useValue(radio.networks$);
	const selectedNetwork = useValue(radio.selectedNetwork$);
	const manualUITags = useValue(prefab.manualUITags$);

	return <TutorialTarget uiTag={manualUITags?.radioPanelNetworks}>
		<div className={classNames(StationsMenuSCSS.networks, ExtendedStationsMenuSCSS.networks)}>
			{networks.map(network => <NetworkItem key={network.name} item={network} selected={network.name === selectedNetwork} />)}
		</div>
	</TutorialTarget>
}
