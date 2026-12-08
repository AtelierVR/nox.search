using Nox.UI.Declarative;
using Nox.UI.Declarative.Layouts;

namespace Nox.Search.Runtime.Clients {
	/// <summary>
	/// Entry of the menu bar of the search: it only renders the icon the bar shows, the page itself is
	/// <see cref="SearchPage"/>.
	/// </summary>
	internal sealed class SearchMenuBar : UiPartDocument {
		private SearchMenuBar(IContext context) : base(context) { }

		internal static IDocument Create(IContext context)
			=> context != null
			? new SearchMenuBar(context).Build()
			: null;

		public override string Path
			=> SearchPage.GetStaticKey();

		public override string Title
			=> "@localizations/search.title";

		public override void OnClick(IContext context)
			=> context?.Tab?.Navigate(SearchPage.GetStaticKey());

		public override bool Active
			=> Context?.Tab?.Document?.Path == SearchPage.GetStaticKey();

		public override UiNode Render(IContext context)
			=> UiLayout.NavIcon("icons/search.png");
	}
}
