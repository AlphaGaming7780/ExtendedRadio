import { ModuleRegistryExtend } from "cs2/modding";
import { radio } from "cs2/bindings";
import { useValue } from "cs2/api";
import { StationsMenuSCSS } from "@game-ui/game/components/radio/radio-panel/stations-menu/stations-menu.module.scss";
import classNames from "classnames";
import ExtendedStationsMenuSCSS from "./Styles/StationsMenu.module.scss";
import { LiveStationsMenu, liveNetworkName } from "./LiveNetwork";
import { NetworkList } from "./NetworkList";
import { SearchResults, search$ } from "./RadioSearch";

export const StationsMenuExtend: ModuleRegistryExtend = (Component: any) => {
	return (props) => {
		const selectedNetwork: string | null = useValue(radio.selectedNetwork$);

		const search = useValue(search$);

		// This defines aspects of the components.
		const { children, ...otherProps } = props || {};

		if (search?.trim()) {
			return <SearchResults className={otherProps.className} />
		} else if (selectedNetwork === "Mix Network") {
			return <div className={classNames(StationsMenuSCSS.stationsMenu, otherProps.className, ExtendedStationsMenuSCSS.stationsMenu)} style={{ width: "74.75rem" }} >
				<NetworkList />
			</div>
		} else if (selectedNetwork === liveNetworkName) {
			return <LiveStationsMenu className={otherProps.className} />
		} else {
			return <Component classNames={classNames(ExtendedStationsMenuSCSS.stationsMenu, otherProps.className) }> {children} </Component>
		}
	};
}
