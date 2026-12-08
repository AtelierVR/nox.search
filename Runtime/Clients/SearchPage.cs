using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nox.CCK.Utils;
using Nox.UI.Declarative;
using Nox.UI.Declarative.Layouts;
using UnityEngine;
using UnityEngine.Events;
using Logger = Nox.CCK.Utils.Logger;

namespace Nox.Search.Runtime.Clients {
	public class SearchPage : UiDocument {
		internal static string GetStaticKey()
			=> "search";

		internal static IDocument Create(IContext context)
			=> context?.Path == GetStaticKey()
				? new SearchPage(context).Build()
				: null;

		public override string Path
			=> GetStaticKey();

		public override string Title
			=> "@localizations/search.title";

		private IContext _context;
		private Dictionary<string, object> _arguments;
		private bool _autoSubmitted;
		private string _notice;

		private readonly Dictionary<string, Sprite> _icons = new();
		private readonly Dictionary<int, ResultVisual> _visuals = new();
		private readonly HashSet<int> _loading = new();

		private sealed class ResultVisual {
			public string Url;
			public Sprite Sprite;
		}

		public SearchPage(IContext context) : base(context) {
			OnWorkerTaskUpdate.AddListener(OnTaskUpdated);
			Main.OnHandlerAdded.AddListener(OnHandlerChanged);
			Main.OnHandlerRemoved.AddListener(OnHandlerChanged);
		}

		private void OnTaskUpdated(WorkerTask task)
			=> Invalidate();

		private void OnHandlerChanged(IHandler handler)
			=> Invalidate();

		public override void Dispose() {
			OnWorkerTaskUpdate.RemoveListener(OnTaskUpdated);
			Main.OnHandlerAdded.RemoveListener(OnHandlerChanged);
			Main.OnHandlerRemoved.RemoveListener(OnHandlerChanged);
			Cancel();
		}

		private string HandlerId {
			get => _handlerId;
			set {
				_handlerId = value;
				var config = Config.Load();
				config.Set("search.last_handler", value);
				config.Save();
			}
		}

		private string _handlerId;
		internal string Query;
		internal string LastQuery;
		internal bool AutoSubmit;

		internal readonly UnityEvent<WorkerTask> OnWorkerTaskUpdate = new();

		internal bool IsEmptyQuery
			=> string.IsNullOrEmpty(Query);

		internal bool IsNewQuery
			=> Query != LastQuery;

		internal IHandler Handler {
			get {
				var handler = HandlerId != null
					? Main.Instance.Get(HandlerId)
					: null;
				handler ??= Main.Instance.Handlers.FirstOrDefault();
				return handler;
			}
			set {
				HandlerId = value?.GetId();
				LastQuery = string.Empty + " ";
			}
		}

		internal bool IsFetching
			=> _tasks.Count > 0
				&& _tasks.Any(t => t.Status is WorkerTaskStatus.Fetching or WorkerTaskStatus.Pending);

		private readonly List<WorkerTask> _tasks = new();

		private readonly List<CacheEntry> _cache = new();

		private sealed class CacheEntry {
			internal string HandlerId;
			internal IFetchOptions Options;
			internal WorkerTask[] Tasks;
		}

		private FetchOptions BuildOptions(string query)
			=> new() {
				Query = query,
				MenuId = _context.Tab.Menu.Id
			};

		private CacheEntry GetCache(IHandler handler, IFetchOptions options) {
			if (handler == null || options == null)
				return null;
			var handlerId = handler.GetId();
			return _cache.Find(
				e => e.HandlerId == handlerId
					&& SearchOptionsComparer.Compare(e.Options, options) == 0
			);
		}

		private void SetCache(IHandler handler, IFetchOptions options, WorkerTask[] tasks) {
			if (handler == null || options == null)
				return;
			var handlerId = handler.GetId();
			_cache.RemoveAll(e => e.HandlerId == handlerId);
			_cache.Add(
				new CacheEntry {
					HandlerId = handlerId,
					Options = options,
					Tasks = tasks,
				}
			);
		}

		internal bool RestoreCache() {
			var handler = Handler;
			var cached = GetCache(handler, BuildOptions(Query));
			if (cached == null)
				return false;
			Cancel();
			_tasks.Clear();
			_tasks.AddRange(cached.Tasks);
			LastQuery = Query;
			return true;
		}

		internal void Cancel() {
			foreach (var cancel in _tasks)
				cancel.Cancel();
			_tasks.Clear();
		}

		async internal UniTask Submit(bool force = false) {
			if (IsFetching)
				return;

			var query = Query;
			LastQuery = query;

			var handler = Handler;
			if (handler == null) {
				Logger.LogDebug($"No handler found with id {HandlerId}");
				_notice = "search.no_handler";
				Invalidate();
				return;
			}

			var workers = handler.GetWorkers();
			if (workers.Length == 0) {
				Logger.LogDebug($"No workers found for handler {handler.GetId()}");
				_notice = "search.no_worker";
				Invalidate();
				return;
			}

			_notice = null;

			var options = BuildOptions(query);
			var cached = force ? null : GetCache(handler, options);
			if (cached != null) {
				Cancel();
				_tasks.Clear();
				_tasks.AddRange(cached.Tasks);
				Invalidate();
				return;
			}

			Cancel();

			foreach (var worker in workers.Where(w => w != null))
				_tasks.Add(
					new WorkerTask {
						Worker = worker,
						Data = BuildOptions(query),
						CancellationToken = new CancellationTokenSource(),
						Timeout = 10d,
					}
				);

			Invalidate();

			var batch = _tasks.ToArray();
			await UniTask.WhenAll(batch.Select(t => t.Execute(this)));

			if (batch.Length > 0 && batch.All(t => t.Status != WorkerTaskStatus.Canceled))
				SetCache(handler, options, batch);
		}

		public override UiNode Render(IContext context) {
			_context = context;
			ApplyArguments(context);

			if (AutoSubmit && !_autoSubmitted) {
				_autoSubmitted = true;
				SubmitNextFrame().Forget();
			}

			return Ui.Row(
				Ui.Props(
					("gap", 32),
					("width", "fill"),
					("height", "fill")
				),
				LeftPanel(),
				RightPanel()
			);
		}

		private async UniTaskVoid SubmitNextFrame() {
			await UniTask.NextFrame(cancellationToken: CancellationToken.None);
			await Submit();
		}

		private void ApplyArguments(IContext context) {
			var arguments = context.Arguments;

			if (ReferenceEquals(_arguments, arguments))
				return;

			_arguments = arguments;

			var handler = context.Get<string>("handler") is { Length: > 0 } id
				? id
				: Config.Load().Get<string>("search.last_handler");
			var query = context.Get<string>("query");
			var auto = context.Get<bool?>("auto") ?? true;

			HandlerId = handler;
			Query = (query ?? string.Empty).Trim();
			LastQuery = (query ?? string.Empty) + " ";
			AutoSubmit = auto;
			_autoSubmitted = false;
		}

		private UiNode LeftPanel()
			=> UiLayout.SideMenu(
				"@localizations/search.title",
				"icons/search.png",
				420f,
				Main.Instance.Handlers.Count == 0
					? State("icons/help.png", "search.no_handler")
					: UiLayout.Body(LeftBody().ToArray())
			);

		private UiNode RightPanel()
			=> UiLayout.Card(
				1f,
				SearchBar(),
				_tasks.Count == 0
					? State("icons/help.png", _notice ?? "search.start_search")
					: UiLayout.Body(RightBody().ToArray())
			);

		private UiNode SearchBar()
			=> Ui.Row(
				Ui.Props(("style", UiLayout.SEARCH_BAR_STYLE)),
				SearchField(),
				SubmitButton()
			);

		private UiNode SearchField() {
			var props = Ui.Props(
				("style", UiLayout.SEARCH_CONTROL_STYLE),
				("value", Query),
				("onChanged", new Action<string>(OnQueryChanged)),
				("onSubmit", new Action<string>(OnQuerySubmitted)),
				("width", "fill"),
				("padding", "@dimen/edge-list")
			);

			props["placeholder"] = "@localizations/" + PlaceholderKey();

			var icon = HandlerIcon(Handler);

			if (icon != null)
				props["icon"] = icon;

			return Ui.Element("input", props, null);
		}

		private string PlaceholderKey() {
			var handler = Handler;

			return handler != null && !string.IsNullOrEmpty(handler.GetPlaceholderKey())
				? handler.GetPlaceholderKey()
				: "search.query.placeholder";
		}

		private UiNode SubmitButton() {
			var icon = IsFetching
				? "icons/cancel.png"
				: IsNewQuery
					? "icons/search.png"
					: "icons/refresh.png";

			return Ui.Button(
				Ui.Props(
					("icon", icon),
					("onPress", new Action(OnSubmitPressed)),
					("style", UiLayout.SEARCH_CONTROL_STYLE),
					("width", 50.7f),
					("padding", 0)
				)
			);
		}

		private void OnSubmitPressed() {
			if (IsFetching) {
				Cancel();
				Invalidate();
				return;
			}

			Submit(true).Forget();
		}

		private IEnumerable<UiNode> LeftBody()
			=> new[] {
				Ui.Column(
					Ui.Props(
						("width", "fill"),
						("height", "auto"),
						("gap", "@dimen/gap-lg"),
						("align", "top-left")
					),
					Rows().ToArray()
				)
			};

		private IEnumerable<UiNode> RightBody()
			=> new[] {
				Ui.Column(
					Ui.Props(
						("width", "fill"),
						("height", "auto"),
						("gap", "@dimen/gap"),
						("align", "top-left")
					),
					Cards().ToArray()
				)
			};

		private IEnumerable<UiNode> Rows() {
			yield return Tips();

			foreach (var handler in Main.Instance.Handlers)
				yield return HandlerRow(handler);
		}

		private IEnumerable<UiNode> Cards() {
			foreach (var task in _tasks.ToArray())
				yield return TaskCard(task);
		}

		private UiNode Tips() {
			var handler = Handler;
			var children = new List<UiNode>(2) {
				Ui.Text(
					"@localizations/search.info.title",
					Ui.Props(("style", UiLayout.CAPTION_STYLE), ("color", "@color/text-strong"))
				)
			};

			if (handler == null || string.IsNullOrEmpty(handler.GetDescriptionKey())) {
				children.Add(
					Ui.Text(
						"@localizations/search.no_handler",
						Ui.Props(("style", UiLayout.BODY_STYLE), ("width", "fill"))
					)
				);
			} else {
				var description = Ui.Props(("style", UiLayout.BODY_STYLE), ("width", "fill"));
				description["text"] = Localized(handler.GetDescriptionKey());

				if (handler.GetDescriptionArguments() is { Length: > 0 } arguments)
					description["args"] = arguments;

				children.Add(Ui.Element("text", description, Array.Empty<UiNode>()));
			}

			return Ui.Column(Ui.Props(("style", UiLayout.BOX_STYLE)), children.ToArray());
		}

		private static UiNode State(string icon, string key)
			=> Ui.Column(
				Ui.Props(("style", UiLayout.STATE_STYLE)),
				Ui.Image(icon, Ui.Props(("style", UiLayout.STATE_ICON_STYLE))),
				Ui.Text(Localized(key), Ui.Props(("style", UiLayout.STATE_LABEL_STYLE)))
			);

		private UiNode HandlerRow(IHandler handler) {
			var active = Handler == handler;
			var children = new List<UiNode>(2);
			var icon = HandlerIcon(handler);

			if (icon != null)
				children.Add(Ui.Image(icon, Ui.Props(("style", UiLayout.LIST_ICON_STYLE))));

			var label = Ui.Props(
				("style", UiLayout.BODY_STYLE),
				("width", "fill"),
				("color", "@color/text-strong")
			);
			label["text"] = Localized(handler.GetTitleKey());

			if (handler.GetTitleArguments() is { Length: > 0 } arguments)
				label["args"] = arguments;

			children.Add(Ui.Element("text", label, Array.Empty<UiNode>()));

			return Ui.Button(
				Ui.Props(
					("key", "handler_" + handler.GetId()),
					("onPress", new Action(() => Select(handler))),
					("style", active ? UiLayout.SEARCH_HANDLER_ACTIVE_STYLE : UiLayout.SEARCH_HANDLER_STYLE),
					("width", "fill")
				),
				Ui.Row(
					Ui.Props(
						("align", "middle-left"),
						("gap", 8),
						("width", "fill"),
						("height", "fill"),
						("padding", "@dimen/edge-list")
					),
					children.ToArray()
				)
			);
		}

		private void OnQueryChanged(string value)
			=> Query = (value ?? string.Empty).Trim();

		private void OnQuerySubmitted(string value) {
			OnQueryChanged(value);
			Submit(true).Forget();
		}

		private void Select(IHandler handler) {
			if (Handler == handler)
				return;

			Handler = handler;

			if (AutoSubmit) {
				Cancel();
				Submit().Forget();
			} else if (!RestoreCache()) {
				Cancel();
				Invalidate();
			}
		}

		private UiNode TaskCard(WorkerTask task) {
			var children = new List<UiNode>(3) {
				Ui.Text(
					Localized(task.Worker.TitleKey),
					Ui.Props(
						("style", UiLayout.CAPTION_STYLE),
						("color", "@color/text-strong"),
						("width", "fill"),
						("args", task.Worker.TitleArguments)
					)
				)
			};

			if (task.Status == WorkerTaskStatus.Completed && task.Result?.Data is { Length: > 0 } data) {
				var tiles = new List<UiNode>(data.Length);

				foreach (var result in data)
					tiles.Add(ResultTile(result));

				children.Add(
					Ui.Grid(
						Ui.Props(
							("gap", 16),
							("cell", new Vector2(203f, 203f)),
							("min-cell", 150f),
							("ratio", task.Worker.Ratio),
							("fit", true),
							("width", "fill"),
							("height", "auto")
						),
						tiles.ToArray()
					)
				);
			} else if (!string.IsNullOrEmpty(task.MessageKey)) {
				children.Add(
					Ui.Text(
						Localized(task.MessageKey),
						Ui.Props(
							("style", UiLayout.BODY_STYLE),
							("width", "fill"),
							("args", task.MessageArgs)
						)
					)
				);
			}

			return Ui.Column(
				Ui.Props(
					("style", UiLayout.BOX_STYLE),
					("width", "fill"),
					("height", "auto")
				),
				children.ToArray()
			);
		}

		private UiNode ResultTile(IResultData data) {
			var visual = Visual(data);
			var children = new List<UiNode>(2);

			if (visual?.Url != null)
				children.Add(Ui.Image(visual.Url, TileImageProps()));
			else if (visual?.Sprite != null)
				children.Add(Ui.Image(visual.Sprite, TileImageProps()));

			var label = Ui.Props(
				("style", UiLayout.TILE_TITLE_STYLE),
				("width", "fill")
			);
			label["text"] = Localized(data.TitleKey);

			if (data.TitleArguments is { Length: > 0 } arguments)
				label["args"] = arguments;

			children.Add(
				Ui.Column(
					Ui.Props(
						("width", "fill"),
						("height", "fill"),
						("align", "lower-left"),
						("gap", 0),
						("padding", "@dimen/gap"),
						("raycast", false)
					),
					Ui.Column(
						Ui.Props(
							("src", "@drawable/row"),
							("slice", true),
							("ppu", 10),
							("material", "@material/background"),
							("background", "white"),
							("width", "fill"),
							("height", "auto"),
							("gap", 0),
							("padding", "@dimen/edge-list"),
							("raycast", false)
						),
						Ui.Element("text", label, Array.Empty<UiNode>())
					)
				)
			);

			return Ui.Button(
				Ui.Props(
					("key", "result_" + data.Id),
					("onPress", new Action(() => data.OnClick(_context.Tab.Menu.Id))),
					("style", UiLayout.TILE_STYLE),
					("width", "fill"),
					("height", "fill"),
					("padding", 0)
				),
				Ui.Element(
					"panel",
					Ui.Props(
						("width", "fill"),
						("height", "fill"),
						("clip", true),
						("raycast", false)
					),
					children.ToArray()
				)
			);
		}

		private static UiProps TileImageProps()
			=> Ui.Props(
				("width", "fill"),
				("height", "fill"),
				("fit", "cover"),
				("inset", "-1,-1,-1,-1"),
				("raycast", false)
			);

		private Sprite HandlerIcon(IHandler handler) {
			if (handler == null)
				return null;

			var id = handler.GetId();

			if (_icons.TryGetValue(id, out var icon))
				return icon;

			var texture = handler.GetIcon();
			icon = texture ? SpriteConvertor.Convert(texture) : null;
			_icons[id] = icon;
			return icon;
		}

		private static string Localized(string key)
			=> string.IsNullOrEmpty(key) ? null : "@localizations/" + key;

		private ResultVisual Visual(IResultData data) {
			if (data == null)
				return null;

			if (_visuals.TryGetValue(data.Id, out var visual))
				return visual;

			if (_loading.Add(data.Id))
				LoadVisual(data).Forget();

			return null;
		}

		private async UniTaskVoid LoadVisual(IResultData data) {
			try {
				var image = await data.Image;

				if (image == null)
					return;

				var visual = new ResultVisual();

				if (image.HasUrl)
					visual.Url = image.Url;
				else if (image.HasTexture)
					visual.Sprite = SpriteConvertor.Convert(image.Texture);

				_visuals[data.Id] = visual;
				Invalidate();
			} catch (Exception exception) {
				Logger.LogDebug($"Search result image failed: {exception.Message}");
			} finally {
				_loading.Remove(data.Id);
			}
		}
	}
}
