using System;
using Pchp.Core;

namespace PeachPied.WordPress.Standard;

/// <summary>WordPress core operations exposed by the request's PHP bridge.</summary>
public interface IWpApp
{
	/// <inheritdoc cref="WpApp.Context"/>
	Context Context { get; }

	/// <inheritdoc cref="WpApp.AddFilter"/>
	void AddFilter(string tag, Delegate @delegate, long priority = 10, long accepted_args = 1);
	/// <inheritdoc cref="WpApp.AddShortcode"/>
	void AddShortcode(string tag, Delegate @delegate);
	/// <inheritdoc cref="WpApp.AddNamedFilter"/>
	void AddNamedFilter(string hookName, string callback, long priority = 10, long acceptedArgs = 1);
	/// <inheritdoc cref="WpApp.AddAction"/>
	void AddAction(string hookName, string callback, long priority = 10, long acceptedArgs = 1);
	/// <inheritdoc cref="WpApp.ApplyFilters"/>
	PhpValue ApplyFilters(string hookName, PhpValue value, params PhpValue[] args);
	/// <inheritdoc cref="WpApp.DoAction"/>
	void DoAction(string hookName, params PhpValue[] args);
	/// <inheritdoc cref="WpApp.AddThemeSupport"/>
	void AddThemeSupport(PhpValue feature, params PhpValue[] args);
	/// <inheritdoc cref="WpApp.RegisterNavMenu"/>
	void RegisterNavMenu(PhpValue location, PhpValue description);
	/// <inheritdoc cref="WpApp.RegisterPostType"/>
	void RegisterPostType(PhpValue postType, PhpValue args);
	/// <inheritdoc cref="WpApp.RegisterTaxonomy"/>
	void RegisterTaxonomy(PhpValue taxonomy, PhpValue objectType, PhpValue args);
	/// <inheritdoc cref="WpApp.RegisterScript"/>
	void RegisterScript(PhpValue handle, PhpValue src, PhpValue deps, PhpValue ver, PhpValue args);
	/// <inheritdoc cref="WpApp.RegisterStyle"/>
	void RegisterStyle(PhpValue handle, PhpValue src, params PhpValue[] args);
	/// <inheritdoc cref="WpApp.EnqueueScript"/>
	void EnqueueScript(string handle);
	/// <inheritdoc cref="WpApp.EnqueueStyle"/>
	void EnqueueStyle(string handle);
	/// <inheritdoc cref="WpApp.GetOption"/>
	PhpValue GetOption(string option);
	/// <inheritdoc cref="WpApp.GetHeader"/>
	void GetHeader(PhpValue name = default);
	/// <inheritdoc cref="WpApp.GetFooter"/>
	void GetFooter(PhpValue name = default);
	/// <inheritdoc cref="WpApp.GetTemplatePart"/>
	void GetTemplatePart(PhpValue slug, PhpValue name = default);
	/// <inheritdoc cref="WpApp.WpHead"/>
	void WpHead();
	/// <inheritdoc cref="WpApp.WpFooter"/>
	void WpFooter();
	/// <inheritdoc cref="WpApp.BlogInfo"/>
	void BlogInfo(PhpValue show);
	/// <inheritdoc cref="WpApp.LanguageAttributes"/>
	void LanguageAttributes();
	/// <inheritdoc cref="WpApp.BodyClass"/>
	void BodyClass();
	/// <inheritdoc cref="WpApp.IsFrontPage"/>
	bool IsFrontPage();
	/// <inheritdoc cref="WpApp.PaginateLinks"/>
	PhpValue PaginateLinks(PhpValue args);
	/// <inheritdoc cref="WpApp.GetPageNumberLink"/>
	PhpValue GetPageNumberLink(PhpValue pagenum, PhpValue escape);
	/// <inheritdoc cref="WpApp.ThePostNavigation"/>
	void ThePostNavigation(PhpValue args);
	/// <inheritdoc cref="WpApp.Translate"/>
	PhpValue Translate(PhpValue text, string domain = "default");
	/// <inheritdoc cref="WpApp.EchoTranslation"/>
	void EchoTranslation(PhpValue text, PhpValue domain);
	/// <inheritdoc cref="WpApp.TranslateWithContext"/>
	PhpValue TranslateWithContext(PhpValue text, PhpValue context);
	/// <inheritdoc cref="WpApp.TranslatePlural"/>
	PhpValue TranslatePlural(PhpValue single, PhpValue plural, PhpValue number, PhpValue domain);
	/// <inheritdoc cref="WpApp.TranslatePluralWithContext"/>
	PhpValue TranslatePluralWithContext(PhpValue single, PhpValue plural, PhpValue number, PhpValue context, PhpValue domain);
	/// <inheritdoc cref="WpApp.TranslateAttribute"/>
	PhpValue TranslateAttribute(PhpValue text, PhpValue domain);
	/// <inheritdoc cref="WpApp.TranslateHtml"/>
	PhpValue TranslateHtml(PhpValue text, PhpValue domain);
	/// <inheritdoc cref="WpApp.EchoTranslatedAttribute"/>
	void EchoTranslatedAttribute(PhpValue text, PhpValue domain);
	/// <inheritdoc cref="WpApp.EscAttr"/>
	PhpValue EscAttr(PhpValue text);
	/// <inheritdoc cref="WpApp.EscHtml"/>
	PhpValue EscHtml(PhpValue text);
	/// <inheritdoc cref="WpApp.EscUrl"/>
	PhpValue EscUrl(PhpValue url);
	/// <inheritdoc cref="WpApp.EscUrlRaw"/>
	PhpValue EscUrlRaw(PhpValue url);
	/// <inheritdoc cref="WpApp.KsesPost"/>
	PhpValue KsesPost(PhpValue data);
	/// <inheritdoc cref="WpApp.SanitizeTitle"/>
	PhpValue SanitizeTitle(PhpValue title);
	/// <inheritdoc cref="WpApp.AutoParagraph"/>
	PhpValue AutoParagraph(PhpValue text);
	/// <inheritdoc cref="WpApp.Texturize"/>
	PhpValue Texturize(PhpValue text);
	/// <inheritdoc cref="WpApp.GetPostThumbnailId"/>
	PhpValue GetPostThumbnailId();
	/// <inheritdoc cref="WpApp.HasPostThumbnail"/>
	bool HasPostThumbnail();
	/// <inheritdoc cref="WpApp.GetThePostThumbnail"/>
	PhpValue GetThePostThumbnail(PhpValue post, PhpValue size, PhpValue attr);
	/// <inheritdoc cref="WpApp.GetAttachmentImage"/>
	PhpValue GetAttachmentImage(PhpValue attachmentId, PhpValue size, PhpValue icon, PhpValue attr);
	/// <inheritdoc cref="WpApp.GetAttachmentImageSizes"/>
	PhpValue GetAttachmentImageSizes(PhpValue attachmentId, PhpValue size);
	/// <inheritdoc cref="WpApp.GetAttachmentImageSrc"/>
	PhpValue GetAttachmentImageSrc(PhpValue attachmentId, PhpValue size);
	/// <inheritdoc cref="WpApp.GetAttachmentImageSrcset"/>
	PhpValue GetAttachmentImageSrcset(PhpValue attachmentId, PhpValue size);
	/// <inheritdoc cref="WpApp.GetAttachmentMetadata"/>
	PhpValue GetAttachmentMetadata(PhpValue attachmentId);
	/// <inheritdoc cref="WpApp.UploadDir"/>
	PhpValue UploadDir();
	/// <inheritdoc cref="WpApp.GetTerm"/>
	PhpValue GetTerm(PhpValue term);
	/// <inheritdoc cref="WpApp.GetTermBy"/>
	PhpValue GetTermBy(PhpValue field, PhpValue value, PhpValue taxonomy);
	/// <inheritdoc cref="WpApp.GetTermMeta"/>
	PhpValue GetTermMeta(PhpValue termId, PhpValue key, PhpValue single);
	/// <inheritdoc cref="WpApp.GetTerms"/>
	PhpValue GetTerms(PhpValue args, PhpValue deprecated);
	/// <inheritdoc cref="WpApp.GetTheTerms"/>
	PhpValue GetTheTerms(PhpValue post, PhpValue taxonomy);
	/// <inheritdoc cref="WpApp.HasTerm"/>
	bool HasTerm(PhpValue term, PhpValue taxonomy);
	/// <inheritdoc cref="WpApp.TaxonomyExists"/>
	bool TaxonomyExists(PhpValue taxonomy);
	/// <inheritdoc cref="WpApp.GetObjectTerms"/>
	PhpValue GetObjectTerms(PhpValue objectIds, PhpValue taxonomies);
	/// <inheritdoc cref="WpApp.CommentId"/>
	void CommentId();
	/// <inheritdoc cref="WpApp.CommentAuthor"/>
	void CommentAuthor();
	/// <inheritdoc cref="WpApp.CommentClass"/>
	void CommentClass();
	/// <inheritdoc cref="WpApp.CommentsOpen"/>
	bool CommentsOpen();
	/// <inheritdoc cref="WpApp.CommentsTemplate"/>
	void CommentsTemplate();
	/// <inheritdoc cref="WpApp.GetCommentDate"/>
	PhpValue GetCommentDate(PhpValue format);
	/// <inheritdoc cref="WpApp.GetCommentMeta"/>
	PhpValue GetCommentMeta(PhpValue commentId, PhpValue key, PhpValue single);
	/// <inheritdoc cref="WpApp.GetCommentsNumber"/>
	PhpValue GetCommentsNumber();
	/// <inheritdoc cref="WpApp.AbsInt"/>
	PhpValue AbsInt(PhpValue maybeint);
	/// <inheritdoc cref="WpApp.GetPermalink"/>
	PhpValue GetPermalink();
	/// <inheritdoc cref="WpApp.GetPost"/>
	PhpValue GetPost(PhpValue post);
	/// <inheritdoc cref="WpApp.GetPostFormat"/>
	PhpValue GetPostFormat();
	/// <inheritdoc cref="WpApp.GetPostPermalink"/>
	PhpValue GetPostPermalink(PhpValue post);
	/// <inheritdoc cref="WpApp.GetQueriedObject"/>
	PhpValue GetQueriedObject();
	/// <inheritdoc cref="WpApp.GetQueriedObjectId"/>
	PhpValue GetQueriedObjectId();
	/// <inheritdoc cref="WpApp.GetStylesheetUri"/>
	PhpValue GetStylesheetUri();
	/// <inheritdoc cref="WpApp.GetTemplateDirectoryUri"/>
	PhpValue GetTemplateDirectoryUri();
	/// <inheritdoc cref="WpApp.GetTheExcerpt"/>
	PhpValue GetTheExcerpt();
	/// <inheritdoc cref="WpApp.GetThePasswordForm"/>
	PhpValue GetThePasswordForm();
	/// <inheritdoc cref="WpApp.GetTheTitle"/>
	PhpValue GetTheTitle(params PhpValue[] args);
	/// <inheritdoc cref="WpApp.IsWpError"/>
	bool IsWpError(PhpValue thing);
	/// <inheritdoc cref="WpApp.PostClass"/>
	void PostClass(string cssClass = "");
	/// <inheritdoc cref="WpApp.PostPasswordRequired"/>
	bool PostPasswordRequired();
	/// <inheritdoc cref="WpApp.RemoveQueryArg"/>
	PhpValue RemoveQueryArg(PhpValue key, PhpValue query);
	/// <inheritdoc cref="WpApp.Selected"/>
	void Selected(PhpValue selected, PhpValue current);
	/// <inheritdoc cref="WpApp.TheId"/>
	void TheId();
	/// <inheritdoc cref="WpApp.TheContent"/>
	void TheContent();
	/// <inheritdoc cref="WpApp.ThePermalink"/>
	void ThePermalink();
	/// <inheritdoc cref="WpApp.TheTitle"/>
	void TheTitle(string before = "", string after = "");
	/// <inheritdoc cref="WpApp.ResetQuery"/>
	void ResetQuery();
}
