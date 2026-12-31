using System.Collections.Generic;
using System.Linq;
using _Project.DataAccess;
using _Project.Items;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine.UIElements;

namespace _Project.Scripts.UI
{
    // В карточке храним только адрес станции и параметры ввода, без ссылки на переиспользуемый снимок.
    public sealed class StationTradeControls
    {
        public VisualElement Panel { get; }
        private readonly GameStateService _state;
        private readonly Label _status;
        private readonly Toggle _external;
        private readonly Toggle _resale;
        private readonly DropdownField _goods;
        private readonly List<ItemKey> _keys = new();
        private int _systemIndex;
        private int _stationId;
        private StationTradeSettings _settings;

        public StationTradeControls(VisualElement panel, GameStateService state)
        {
            Panel = panel;
            _state = state;
            _status = panel.Q<Label>("TradeStatus");
            _external = panel.Q<Toggle>("ExternalTrade");
            _goods = panel.Q<DropdownField>("TradeGoods");
            _resale = panel.Q<Toggle>("Resale");
            _external.RegisterValueChangedCallback(_ => Submit());
            _resale.RegisterValueChangedCallback(_ => Submit());
            _goods.RegisterValueChangedCallback(_ => ShowSelection());
        }

        public void Show(int systemIndex, in Station station)
        {
            var trade = _state.CanContactStations && station.Owner?.FractionType == EFractionTypes.Player
                ? station.Module<TradeModuleData>() : null;
            Panel.style.display = trade == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (trade == null) return;

            _systemIndex = systemIndex;
            _stationId = station.Uid.Id;
            _settings = trade.Settings;
            if (_keys.Count == 0) LoadGoods();
            bool editable = _state.CanEdit;
            _status.text = editable ? "Trade settings" : "Pause to edit trade";
            _external.SetEnabled(editable);
            _goods.SetEnabled(editable && _keys.Count > 0);
            _resale.SetEnabled(editable && _keys.Count > 0);
            ShowSelection();
        }

        // Список каталога строим один раз при открытии собственной станции.
        private void LoadGoods()
        {
            var choices = new List<string>();
            foreach (var item in CATALOG.ItemsById.Values.OrderBy(i => i.Name))
            {
                var key = new ItemKey(EItemType.Item, item.Id);
                if (!StationTradePlanner.IsTradable(key)) continue;
                _keys.Add(key);
                choices.Add(string.IsNullOrWhiteSpace(item.Name) ? item.Key : item.Name);
            }
            _goods.choices = choices;
            if (_keys.Count > 0) _goods.index = 0;
        }

        private void ShowSelection()
        {
            _external.SetValueWithoutNotify(_settings.AllowExternalTrade);
            _resale.SetValueWithoutNotify(_goods.index >= 0 && _settings.Includes(_keys[_goods.index]));
        }

        private void Submit()
        {
            var goods = new List<ItemKey>(_settings.Resale);
            if (_goods.index >= 0)
            {
                var key = _keys[_goods.index];
                if (!_resale.value) goods.Remove(key);
                else if (!goods.Contains(key)) goods.Add(key);
            }
            // Следующая правка опирается на уже принятый ассортимент станции.
            if (!_state.TrySetStationTrade(_systemIndex, _stationId, _external.value, goods.ToArray()))
            {
                ShowSelection();
                return;
            }
            foreach (var station in _state.Current.Systems[_systemIndex].Stations)
                if (station.Uid.Id == _stationId) { Show(_systemIndex, station); break; }
        }
    }
}
