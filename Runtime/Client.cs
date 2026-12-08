using System;
using Nox.CCK.Mods.Cores;
using Nox.CCK.Mods.Initializers;
using Nox.CCK.Utils;
using Nox.Search.Runtime.Clients;
using Nox.UI;
using Nox.UI.Declarative;

namespace Nox.Search.Runtime {
	public class Client : IClientModInitializer {
		static internal IUiAPI UiAPI
			=> Main.Instance.CoreAPI.ModAPI
				.GetMod("ui")
				?.GetInstance<IUiAPI>();

		public static T GetAsset<T>(ResourceIdentifier path) where T : UnityEngine.Object
			=> Main.Instance.CoreAPI.AssetAPI.GetAsset<T>(path);

		private uint[] _documents = Array.Empty<uint>();

		internal static Client           Instance;
		internal        IClientModCoreAPI CoreAPI;

		public void OnInitializeClient(IClientModCoreAPI api) {
			Instance = this;
			CoreAPI  = api;

			if (UiAPI != null) {
				_documents = new[] {
					UiAPI.Documents.Register(new DocumentGenerator(SearchPage.Create)),
					UiAPI.Documents.Register(new PartGenerator(
						SearchMenuBar.Create,
						compare: document => 900,
						compatible: part => part.Key == MenuPart.Main
					))
				};
			}
		}

		public void OnDisposeClient() {
			foreach (var document in _documents)
				UiAPI?.Documents?.Unregister(document);

			_documents = Array.Empty<uint>();

			CoreAPI  = null;
			Instance = null;
		}
	}
}
