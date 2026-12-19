using System;
using Pchp.Core;

namespace PeachPied.WordPress.Standard;

/// <summary>
/// Represents a WordPress website.
/// </summary>
[PhpType] // The class is visible to the PHP code that references this assembly.
public abstract class WpApp : IWpApp
{
	/// <summary>
	/// Do not modify.
	/// Well-known form recognized by the compiler.
	/// </summary>
	protected readonly Context _ctx;

	/// <summary>
	/// Minimal constructor that initializes runtime context.
	/// The .ctor is called implicitly by derived PHP class.
	/// </summary>
	protected WpApp(Context ctx)
	{
		_ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
	}

	/// <summary>
	/// Runtime context of the application.
	/// Representing the current web request.
	/// </summary>
	public Context Context => _ctx;

	/// <summary>
	/// Calls <c>add_filter</c> function, see https://developer.wordpress.org/reference/functions/add_filter/.
	/// </summary>
	public abstract void AddFilter(string tag, Delegate @delegate, long priority = 10, long accepted_args = 1);

	/// <summary>
	/// Adds shortcode.
	/// </summary>
	/// <param name="tag">Shortcode tag name.</param>
	/// <param name="delegate"><see cref="shortcode_handler"/> to process shortcode in posts.</param>
	public abstract void AddShortcode(string tag, Delegate @delegate);

	// Hooks and theme setup

	/// <summary>Calls <c>add_filter</c>.</summary>
	public abstract void AddNamedFilter(string hookName, string callback, long priority = 10, long acceptedArgs = 1);

	/// <summary>Calls <c>add_action</c>.</summary>
	public abstract void AddAction(string hookName, string callback, long priority = 10, long acceptedArgs = 1);

	/// <summary>Calls <c>apply_filters</c>.</summary>
	public abstract PhpValue ApplyFilters(string hookName, PhpValue value, params PhpValue[] args);

	/// <summary>Calls <c>do_action</c>.</summary>
	public abstract void DoAction(string hookName, params PhpValue[] args);

	/// <summary>Calls <c>add_theme_support</c>.</summary>
	public abstract void AddThemeSupport(PhpValue feature, params PhpValue[] args);

	/// <summary>Calls <c>register_nav_menu</c>.</summary>
	public abstract void RegisterNavMenu(PhpValue location, PhpValue description);

	/// <summary>Calls <c>register_post_type</c>.</summary>
	public abstract void RegisterPostType(PhpValue postType, PhpValue args);

	/// <summary>Calls <c>register_taxonomy</c>.</summary>
	public abstract void RegisterTaxonomy(PhpValue taxonomy, PhpValue objectType, PhpValue args);

	/// <summary>Calls <c>wp_register_script</c>.</summary>
	public abstract void RegisterScript(PhpValue handle, PhpValue src, PhpValue deps, PhpValue ver, PhpValue args);

	/// <summary>Calls <c>wp_register_style</c>.</summary>
	public abstract void RegisterStyle(PhpValue handle, PhpValue src, params PhpValue[] args);

	/// <summary>Enqueues an already registered script.</summary>
	public abstract void EnqueueScript(string handle);

	/// <summary>Enqueues an already registered stylesheet.</summary>
	public abstract void EnqueueStyle(string handle);

	/// <summary>Reads an option using WordPress's default for missing values.</summary>
	public abstract PhpValue GetOption(string option);

	// Templates and navigation

	/// <summary>Calls <c>get_header</c>.</summary>
	public abstract void GetHeader(PhpValue name = default);

	/// <summary>Calls <c>get_footer</c>.</summary>
	public abstract void GetFooter(PhpValue name = default);

	/// <summary>Calls <c>get_template_part</c>.</summary>
	public abstract void GetTemplatePart(PhpValue slug, PhpValue name = default);

	/// <summary>Calls <c>wp_head</c>.</summary>
	public abstract void WpHead();

	/// <summary>Calls <c>wp_footer</c>.</summary>
	public abstract void WpFooter();

	/// <summary>Calls <c>bloginfo</c>.</summary>
	public abstract void BlogInfo(PhpValue show);

	/// <summary>Calls <c>language_attributes</c>.</summary>
	public abstract void LanguageAttributes();

	/// <summary>Calls <c>body_class</c>.</summary>
	public abstract void BodyClass();

	/// <summary>Calls <c>is_front_page</c>.</summary>
	public abstract bool IsFrontPage();

	/// <summary>Calls <c>paginate_links</c>.</summary>
	public abstract PhpValue PaginateLinks(PhpValue args);

	/// <summary>Calls <c>get_pagenum_link</c>.</summary>
	public abstract PhpValue GetPageNumberLink(PhpValue pagenum, PhpValue escape);

	/// <summary>Calls <c>the_post_navigation</c>.</summary>
	public abstract void ThePostNavigation(PhpValue args);

	// Translation and formatting

	/// <summary>Calls <c>__</c>.</summary>
	public abstract PhpValue Translate(PhpValue text, string domain = "default");

	/// <summary>Calls <c>_e</c>.</summary>
	public abstract void EchoTranslation(PhpValue text, PhpValue domain);

	/// <summary>Calls <c>_x</c>.</summary>
	public abstract PhpValue TranslateWithContext(PhpValue text, PhpValue context);

	/// <summary>Calls <c>_n</c>.</summary>
	public abstract PhpValue TranslatePlural(PhpValue single, PhpValue plural, PhpValue number, PhpValue domain);

	/// <summary>Calls <c>_nx</c>.</summary>
	public abstract PhpValue TranslatePluralWithContext(PhpValue single, PhpValue plural, PhpValue number, PhpValue context, PhpValue domain);

	/// <summary>Calls <c>esc_attr__</c>.</summary>
	public abstract PhpValue TranslateAttribute(PhpValue text, PhpValue domain);

	/// <summary>Calls <c>esc_html__</c>.</summary>
	public abstract PhpValue TranslateHtml(PhpValue text, PhpValue domain);

	/// <summary>Calls <c>esc_attr_e</c>.</summary>
	public abstract void EchoTranslatedAttribute(PhpValue text, PhpValue domain);

	/// <summary>Calls <c>esc_attr</c>.</summary>
	public abstract PhpValue EscAttr(PhpValue text);

	/// <summary>Calls <c>esc_html</c>.</summary>
	public abstract PhpValue EscHtml(PhpValue text);

	/// <summary>Calls <c>esc_url</c>.</summary>
	public abstract PhpValue EscUrl(PhpValue url);

	/// <summary>Calls <c>esc_url_raw</c>.</summary>
	public abstract PhpValue EscUrlRaw(PhpValue url);

	/// <summary>Calls <c>wp_kses_post</c>.</summary>
	public abstract PhpValue KsesPost(PhpValue data);

	/// <summary>Calls <c>sanitize_title</c>.</summary>
	public abstract PhpValue SanitizeTitle(PhpValue title);

	/// <summary>Calls <c>wpautop</c>.</summary>
	public abstract PhpValue AutoParagraph(PhpValue text);

	/// <summary>Calls <c>wptexturize</c>.</summary>
	public abstract PhpValue Texturize(PhpValue text);

	// Media

	/// <summary>Calls <c>get_post_thumbnail_id</c>.</summary>
	public abstract PhpValue GetPostThumbnailId();

	/// <summary>Calls <c>has_post_thumbnail</c>.</summary>
	public abstract bool HasPostThumbnail();

	/// <summary>Calls <c>get_the_post_thumbnail</c>.</summary>
	public abstract PhpValue GetThePostThumbnail(PhpValue post, PhpValue size, PhpValue attr);

	/// <summary>Calls <c>wp_get_attachment_image</c>.</summary>
	public abstract PhpValue GetAttachmentImage(PhpValue attachmentId, PhpValue size, PhpValue icon, PhpValue attr);

	/// <summary>Calls <c>wp_get_attachment_image_sizes</c>.</summary>
	public abstract PhpValue GetAttachmentImageSizes(PhpValue attachmentId, PhpValue size);

	/// <summary>Calls <c>wp_get_attachment_image_src</c>.</summary>
	public abstract PhpValue GetAttachmentImageSrc(PhpValue attachmentId, PhpValue size);

	/// <summary>Calls <c>wp_get_attachment_image_srcset</c>.</summary>
	public abstract PhpValue GetAttachmentImageSrcset(PhpValue attachmentId, PhpValue size);

	/// <summary>Calls <c>wp_get_attachment_metadata</c>.</summary>
	public abstract PhpValue GetAttachmentMetadata(PhpValue attachmentId);

	/// <summary>Calls <c>wp_upload_dir</c>.</summary>
	public abstract PhpValue UploadDir();

	// Terms and taxonomies

	/// <summary>Calls <c>get_term</c>.</summary>
	public abstract PhpValue GetTerm(PhpValue term);

	/// <summary>Calls <c>get_term_by</c>.</summary>
	public abstract PhpValue GetTermBy(PhpValue field, PhpValue value, PhpValue taxonomy);

	/// <summary>Calls <c>get_term_meta</c>.</summary>
	public abstract PhpValue GetTermMeta(PhpValue termId, PhpValue key, PhpValue single);

	/// <summary>Calls <c>get_terms</c>.</summary>
	public abstract PhpValue GetTerms(PhpValue args, PhpValue deprecated);

	/// <summary>Calls <c>get_the_terms</c>.</summary>
	public abstract PhpValue GetTheTerms(PhpValue post, PhpValue taxonomy);

	/// <summary>Calls <c>has_term</c>.</summary>
	public abstract bool HasTerm(PhpValue term, PhpValue taxonomy);

	/// <summary>Calls <c>taxonomy_exists</c>.</summary>
	public abstract bool TaxonomyExists(PhpValue taxonomy);

	/// <summary>Calls <c>wp_get_object_terms</c>.</summary>
	public abstract PhpValue GetObjectTerms(PhpValue objectIds, PhpValue taxonomies);

	// Comments

	/// <summary>Calls <c>comment_ID</c>.</summary>
	public abstract void CommentId();

	/// <summary>Calls <c>comment_author</c>.</summary>
	public abstract void CommentAuthor();

	/// <summary>Calls <c>comment_class</c>.</summary>
	public abstract void CommentClass();

	/// <summary>Calls <c>comments_open</c>.</summary>
	public abstract bool CommentsOpen();

	/// <summary>Calls <c>comments_template</c>.</summary>
	public abstract void CommentsTemplate();

	/// <summary>Calls <c>get_comment_date</c>.</summary>
	public abstract PhpValue GetCommentDate(PhpValue format);

	/// <summary>Calls <c>get_comment_meta</c>.</summary>
	public abstract PhpValue GetCommentMeta(PhpValue commentId, PhpValue key, PhpValue single);

	/// <summary>Calls <c>get_comments_number</c>.</summary>
	public abstract PhpValue GetCommentsNumber();

	// Posts and other WordPress functions

	/// <summary>Calls <c>absint</c>.</summary>
	public abstract PhpValue AbsInt(PhpValue maybeint);

	/// <summary>Calls <c>get_permalink</c>.</summary>
	public abstract PhpValue GetPermalink();

	/// <summary>Calls <c>get_post</c>.</summary>
	public abstract PhpValue GetPost(PhpValue post);

	/// <summary>Calls <c>get_post_format</c>.</summary>
	public abstract PhpValue GetPostFormat();

	/// <summary>Calls <c>get_post_permalink</c>.</summary>
	public abstract PhpValue GetPostPermalink(PhpValue post);

	/// <summary>Calls <c>get_queried_object</c>.</summary>
	public abstract PhpValue GetQueriedObject();

	/// <summary>Calls <c>get_queried_object_id</c>.</summary>
	public abstract PhpValue GetQueriedObjectId();

	/// <summary>Calls <c>get_stylesheet_uri</c>.</summary>
	public abstract PhpValue GetStylesheetUri();

	/// <summary>Calls <c>get_template_directory_uri</c>.</summary>
	public abstract PhpValue GetTemplateDirectoryUri();

	/// <summary>Calls <c>get_the_excerpt</c>.</summary>
	public abstract PhpValue GetTheExcerpt();

	/// <summary>Calls <c>get_the_password_form</c>.</summary>
	public abstract PhpValue GetThePasswordForm();

	/// <summary>Calls <c>get_the_title</c>.</summary>
	public abstract PhpValue GetTheTitle(params PhpValue[] args);

	/// <summary>Calls <c>is_wp_error</c>.</summary>
	public abstract bool IsWpError(PhpValue thing);

	/// <summary>Calls <c>post_class</c>.</summary>
	public abstract void PostClass(string cssClass = "");

	/// <summary>Calls <c>post_password_required</c>.</summary>
	public abstract bool PostPasswordRequired();

	/// <summary>Calls <c>remove_query_arg</c>.</summary>
	public abstract PhpValue RemoveQueryArg(PhpValue key, PhpValue query);

	/// <summary>Calls <c>selected</c>.</summary>
	public abstract void Selected(PhpValue selected, PhpValue current);

	/// <summary>Calls <c>the_ID</c>.</summary>
	public abstract void TheId();

	/// <summary>Calls <c>the_content</c>.</summary>
	public abstract void TheContent();

	/// <summary>Calls <c>the_permalink</c>.</summary>
	public abstract void ThePermalink();

	/// <summary>Calls <c>the_title</c>.</summary>
	public abstract void TheTitle(string before = "", string after = "");

	/// <summary>Calls <c>wp_reset_query</c>.</summary>
	public abstract void ResetQuery();
}