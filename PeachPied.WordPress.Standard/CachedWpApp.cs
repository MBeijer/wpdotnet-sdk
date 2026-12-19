using System;
using Microsoft.Extensions.Caching.Memory;
using Pchp.Core;

namespace PeachPied.WordPress.Standard;

/// <summary>Reuse stable bridge reads only for the lifetime of the current PHP request.</summary>
public sealed class CachedWpApp : IWpApp
{
	private readonly IWpApp _inner;
	private readonly IMemoryCache _cache;
	private object _generation = new();

	/// <summary>Wrap the current WordPress bridge with a dedicated request-scoped cache.</summary>
	public CachedWpApp(IWpApp inner, IMemoryCache cache)
	{
		_inner = inner ?? throw new ArgumentNullException(nameof(inner));
		_cache = cache ?? throw new ArgumentNullException(nameof(cache));

		// Invalidate before any later action can render with an earlier value.
		Action invalidate = () => _generation = new object();
		foreach (var hook in new[]
		{
			"added_option", "updated_option", "deleted_option", "switch_blog", "switch_theme",
			"change_locale", "set_current_user", "clean_post_cache", "clean_term_cache", "clean_comment_cache",
			"added_post_meta", "updated_post_meta", "deleted_post_meta",
			"added_term_meta", "updated_term_meta", "deleted_term_meta",
			"added_comment_meta", "updated_comment_meta", "deleted_comment_meta"
		})
			inner.AddFilter(hook, invalidate, int.MinValue, 0);
	}

	/// <inheritdoc/>
	public Context Context => _inner.Context;

	private bool Filtered(params ReadOnlySpan<string> hooks)
	{
		if (Context.Globals["wp_filter"].AsArray() is not { } filters || filters.ContainsKey("all"))
			return true;
		foreach (var hook in hooks)
			if (filters.ContainsKey(hook)) return true;
		return false;
	}

	private PhpValue Read(object key, Func<PhpValue> load)
	{
		var entry = (Generation: _generation, key);

		if (_cache.TryGetValue(entry, out PhpValue cached))
			return cached.DeepCopy();

		var result = load();

		if (entry.Generation == _generation && result.TypeCode is PhpTypeCode.PhpArray or PhpTypeCode.String
		    or PhpTypeCode.Long or PhpTypeCode.Double or PhpTypeCode.Boolean)
			_cache.Set(entry, result.DeepCopy(), new MemoryCacheEntryOptions().SetSize(1));

		return result;
	}

	/// <inheritdoc/>
	public PhpValue GetTemplateDirectoryUri() =>
		Filtered("template_directory_uri", "theme_root_uri", "template", "option_template", "pre_option_template")
			? _inner.GetTemplateDirectoryUri()
			: Read(nameof(GetTemplateDirectoryUri), _inner.GetTemplateDirectoryUri);

	/// <inheritdoc/>
	public PhpValue GetStylesheetUri() =>
		Filtered("stylesheet_uri", "stylesheet_directory_uri", "theme_root_uri", "stylesheet", "option_stylesheet", "pre_option_stylesheet")
			? _inner.GetStylesheetUri()
			: Read(nameof(GetStylesheetUri), _inner.GetStylesheetUri);

	/// <inheritdoc/>
	public PhpValue GetOption(string option) =>
		string.IsNullOrWhiteSpace(option) || option.Length > 191 || option != option.Trim() ||
		Filtered("pre_option", "pre_option_" + option, "option_" + option, "default_option_" + option, "alloptions", "pre_wp_load_alloptions")
			? _inner.GetOption(option)
			: Read((nameof(GetOption), option), () => _inner.GetOption(option));

	/// <inheritdoc/>
	public PhpValue GetAttachmentMetadata(PhpValue attachmentId) =>
		!ExplicitId(attachmentId) || Filtered("get_post_metadata", "default_post_metadata", "wp_get_attachment_metadata")
			? _inner.GetAttachmentMetadata(attachmentId)
			: Read((nameof(GetAttachmentMetadata), attachmentId.ToLong()), () => _inner.GetAttachmentMetadata(attachmentId));

	/// <inheritdoc/>
	public PhpValue GetTermMeta(PhpValue termId, PhpValue key, PhpValue single) =>
		!CanReadMeta(termId, key, single) || Filtered("get_term_metadata", "default_term_metadata")
			? _inner.GetTermMeta(termId, key, single)
			: Read((nameof(GetTermMeta), termId.ToLong(), key.String, single.ToBoolean()), () => _inner.GetTermMeta(termId, key, single));

	/// <inheritdoc/>
	public PhpValue GetCommentMeta(PhpValue commentId, PhpValue key, PhpValue single) =>
		!CanReadMeta(commentId, key, single) || Filtered("get_comment_metadata", "default_comment_metadata")
			? _inner.GetCommentMeta(commentId, key, single)
			: Read((nameof(GetCommentMeta), commentId.ToLong(), key.String, single.ToBoolean()), () => _inner.GetCommentMeta(commentId, key, single));

	private static bool ExplicitId(PhpValue id) => id.TypeCode == PhpTypeCode.Long && id.ToLong() > 0;

	private static bool CanReadMeta(PhpValue id, PhpValue key, PhpValue single) =>
		ExplicitId(id) && key.TypeCode == PhpTypeCode.String && key.String.Length is > 0 and <= 255 && single.TypeCode == PhpTypeCode.Boolean;

	// Output, mutable objects, filters and the current loop must always reach WordPress.
	/// <inheritdoc/>
	public void AddFilter(string tag, Delegate @delegate, long priority = 10, long accepted_args = 1) => _inner.AddFilter(tag, @delegate, priority, accepted_args);
	/// <inheritdoc/>
	public void AddShortcode(string tag, Delegate @delegate) => _inner.AddShortcode(tag, @delegate);
	/// <inheritdoc/>
	public void AddNamedFilter(string hookName, string callback, long priority = 10, long acceptedArgs = 1) => _inner.AddNamedFilter(hookName, callback, priority, acceptedArgs);
	/// <inheritdoc/>
	public void AddAction(string hookName, string callback, long priority = 10, long acceptedArgs = 1) => _inner.AddAction(hookName, callback, priority, acceptedArgs);
	/// <inheritdoc/>
	public PhpValue ApplyFilters(string hookName, PhpValue value, params PhpValue[] args) => _inner.ApplyFilters(hookName, value, args);
	/// <inheritdoc/>
	public void DoAction(string hookName, params PhpValue[] args) => _inner.DoAction(hookName, args);
	/// <inheritdoc/>
	public void AddThemeSupport(PhpValue feature, params PhpValue[] args) => _inner.AddThemeSupport(feature, args);
	/// <inheritdoc/>
	public void RegisterNavMenu(PhpValue location, PhpValue description) => _inner.RegisterNavMenu(location, description);
	/// <inheritdoc/>
	public void RegisterPostType(PhpValue postType, PhpValue args) => _inner.RegisterPostType(postType, args);
	/// <inheritdoc/>
	public void RegisterTaxonomy(PhpValue taxonomy, PhpValue objectType, PhpValue args) => _inner.RegisterTaxonomy(taxonomy, objectType, args);
	/// <inheritdoc/>
	public void RegisterScript(PhpValue handle, PhpValue src, PhpValue deps, PhpValue ver, PhpValue args) => _inner.RegisterScript(handle, src, deps, ver, args);
	/// <inheritdoc/>
	public void RegisterStyle(PhpValue handle, PhpValue src, params PhpValue[] args) => _inner.RegisterStyle(handle, src, args);
	/// <inheritdoc/>
	public void EnqueueScript(string handle) => _inner.EnqueueScript(handle);
	/// <inheritdoc/>
	public void EnqueueStyle(string handle) => _inner.EnqueueStyle(handle);
	/// <inheritdoc/>
	public void GetHeader(PhpValue name = default) => _inner.GetHeader(name);
	/// <inheritdoc/>
	public void GetFooter(PhpValue name = default) => _inner.GetFooter(name);
	/// <inheritdoc/>
	public void GetTemplatePart(PhpValue slug, PhpValue name = default) => _inner.GetTemplatePart(slug, name);
	/// <inheritdoc/>
	public void WpHead() => _inner.WpHead();
	/// <inheritdoc/>
	public void WpFooter() => _inner.WpFooter();
	/// <inheritdoc/>
	public void BlogInfo(PhpValue show) => _inner.BlogInfo(show);
	/// <inheritdoc/>
	public void LanguageAttributes() => _inner.LanguageAttributes();
	/// <inheritdoc/>
	public void BodyClass() => _inner.BodyClass();
	/// <inheritdoc/>
	public bool IsFrontPage() => _inner.IsFrontPage();
	/// <inheritdoc/>
	public PhpValue PaginateLinks(PhpValue args) => _inner.PaginateLinks(args);
	/// <inheritdoc/>
	public PhpValue GetPageNumberLink(PhpValue pagenum, PhpValue escape) => _inner.GetPageNumberLink(pagenum, escape);
	/// <inheritdoc/>
	public void ThePostNavigation(PhpValue args) => _inner.ThePostNavigation(args);
	/// <inheritdoc/>
	public PhpValue Translate(PhpValue text, string domain = "default") => _inner.Translate(text, domain);
	/// <inheritdoc/>
	public void EchoTranslation(PhpValue text, PhpValue domain) => _inner.EchoTranslation(text, domain);
	/// <inheritdoc/>
	public PhpValue TranslateWithContext(PhpValue text, PhpValue context) => _inner.TranslateWithContext(text, context);
	/// <inheritdoc/>
	public PhpValue TranslatePlural(PhpValue single, PhpValue plural, PhpValue number, PhpValue domain) => _inner.TranslatePlural(single, plural, number, domain);
	/// <inheritdoc/>
	public PhpValue TranslatePluralWithContext(PhpValue single, PhpValue plural, PhpValue number, PhpValue context, PhpValue domain) => _inner.TranslatePluralWithContext(single, plural, number, context, domain);
	/// <inheritdoc/>
	public PhpValue TranslateAttribute(PhpValue text, PhpValue domain) => _inner.TranslateAttribute(text, domain);
	/// <inheritdoc/>
	public PhpValue TranslateHtml(PhpValue text, PhpValue domain) => _inner.TranslateHtml(text, domain);
	/// <inheritdoc/>
	public void EchoTranslatedAttribute(PhpValue text, PhpValue domain) => _inner.EchoTranslatedAttribute(text, domain);
	/// <inheritdoc/>
	public PhpValue EscAttr(PhpValue text) => _inner.EscAttr(text);
	/// <inheritdoc/>
	public PhpValue EscHtml(PhpValue text) => _inner.EscHtml(text);
	/// <inheritdoc/>
	public PhpValue EscUrl(PhpValue url) => _inner.EscUrl(url);
	/// <inheritdoc/>
	public PhpValue EscUrlRaw(PhpValue url) => _inner.EscUrlRaw(url);
	/// <inheritdoc/>
	public PhpValue KsesPost(PhpValue data) => _inner.KsesPost(data);
	/// <inheritdoc/>
	public PhpValue SanitizeTitle(PhpValue title) => _inner.SanitizeTitle(title);
	/// <inheritdoc/>
	public PhpValue AutoParagraph(PhpValue text) => _inner.AutoParagraph(text);
	/// <inheritdoc/>
	public PhpValue Texturize(PhpValue text) => _inner.Texturize(text);
	/// <inheritdoc/>
	public PhpValue GetPostThumbnailId() => _inner.GetPostThumbnailId();
	/// <inheritdoc/>
	public bool HasPostThumbnail() => _inner.HasPostThumbnail();
	/// <inheritdoc/>
	public PhpValue GetThePostThumbnail(PhpValue post, PhpValue size, PhpValue attr) => _inner.GetThePostThumbnail(post, size, attr);
	/// <inheritdoc/>
	public PhpValue GetAttachmentImage(PhpValue attachmentId, PhpValue size, PhpValue icon, PhpValue attr) => _inner.GetAttachmentImage(attachmentId, size, icon, attr);
	/// <inheritdoc/>
	public PhpValue GetAttachmentImageSizes(PhpValue attachmentId, PhpValue size) => _inner.GetAttachmentImageSizes(attachmentId, size);
	/// <inheritdoc/>
	public PhpValue GetAttachmentImageSrc(PhpValue attachmentId, PhpValue size) => _inner.GetAttachmentImageSrc(attachmentId, size);
	/// <inheritdoc/>
	public PhpValue GetAttachmentImageSrcset(PhpValue attachmentId, PhpValue size) => _inner.GetAttachmentImageSrcset(attachmentId, size);
	/// <inheritdoc/>
	public PhpValue UploadDir() => _inner.UploadDir();
	/// <inheritdoc/>
	public PhpValue GetTerm(PhpValue term) => _inner.GetTerm(term);
	/// <inheritdoc/>
	public PhpValue GetTermBy(PhpValue field, PhpValue value, PhpValue taxonomy) => _inner.GetTermBy(field, value, taxonomy);
	/// <inheritdoc/>
	public PhpValue GetTerms(PhpValue args, PhpValue deprecated) => _inner.GetTerms(args, deprecated);
	/// <inheritdoc/>
	public PhpValue GetTheTerms(PhpValue post, PhpValue taxonomy) => _inner.GetTheTerms(post, taxonomy);
	/// <inheritdoc/>
	public bool HasTerm(PhpValue term, PhpValue taxonomy) => _inner.HasTerm(term, taxonomy);
	/// <inheritdoc/>
	public bool TaxonomyExists(PhpValue taxonomy) => _inner.TaxonomyExists(taxonomy);
	/// <inheritdoc/>
	public PhpValue GetObjectTerms(PhpValue objectIds, PhpValue taxonomies) => _inner.GetObjectTerms(objectIds, taxonomies);
	/// <inheritdoc/>
	public void CommentId() => _inner.CommentId();
	/// <inheritdoc/>
	public void CommentAuthor() => _inner.CommentAuthor();
	/// <inheritdoc/>
	public void CommentClass() => _inner.CommentClass();
	/// <inheritdoc/>
	public bool CommentsOpen() => _inner.CommentsOpen();
	/// <inheritdoc/>
	public void CommentsTemplate() => _inner.CommentsTemplate();
	/// <inheritdoc/>
	public PhpValue GetCommentDate(PhpValue format) => _inner.GetCommentDate(format);
	/// <inheritdoc/>
	public PhpValue GetCommentsNumber() => _inner.GetCommentsNumber();
	/// <inheritdoc/>
	public PhpValue AbsInt(PhpValue maybeint) => _inner.AbsInt(maybeint);
	/// <inheritdoc/>
	public PhpValue GetPermalink() => _inner.GetPermalink();
	/// <inheritdoc/>
	public PhpValue GetPost(PhpValue post) => _inner.GetPost(post);
	/// <inheritdoc/>
	public PhpValue GetPostFormat() => _inner.GetPostFormat();
	/// <inheritdoc/>
	public PhpValue GetPostPermalink(PhpValue post) => _inner.GetPostPermalink(post);
	/// <inheritdoc/>
	public PhpValue GetQueriedObject() => _inner.GetQueriedObject();
	/// <inheritdoc/>
	public PhpValue GetQueriedObjectId() => _inner.GetQueriedObjectId();
	/// <inheritdoc/>
	public PhpValue GetTheExcerpt() => _inner.GetTheExcerpt();
	/// <inheritdoc/>
	public PhpValue GetThePasswordForm() => _inner.GetThePasswordForm();
	/// <inheritdoc/>
	public PhpValue GetTheTitle(params PhpValue[] args) => _inner.GetTheTitle(args);
	/// <inheritdoc/>
	public bool IsWpError(PhpValue thing) => _inner.IsWpError(thing);
	/// <inheritdoc/>
	public void PostClass(string cssClass = "") => _inner.PostClass(cssClass);
	/// <inheritdoc/>
	public bool PostPasswordRequired() => _inner.PostPasswordRequired();
	/// <inheritdoc/>
	public PhpValue RemoveQueryArg(PhpValue key, PhpValue query) => _inner.RemoveQueryArg(key, query);
	/// <inheritdoc/>
	public void Selected(PhpValue selected, PhpValue current) => _inner.Selected(selected, current);
	/// <inheritdoc/>
	public void TheId() => _inner.TheId();
	/// <inheritdoc/>
	public void TheContent() => _inner.TheContent();
	/// <inheritdoc/>
	public void ThePermalink() => _inner.ThePermalink();
	/// <inheritdoc/>
	public void TheTitle(string before = "", string after = "") => _inner.TheTitle(before, after);
	/// <inheritdoc/>
	public void ResetQuery() => _inner.ResetQuery();
}