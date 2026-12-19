<?php
/**
 * @package PeachPied.WordPress.DotNetBridge
 */
/*
Plugin Name: PeachPied.WordPress.DotNetBridge
Plugin URI: https://github.com/iolevel/wpdotnet-sdk
Description: Plugin that provides bridge between WordPress API and .NET.
Tags: peachpie, wpdotnet
Author: iolevel s.r.o.
*/

namespace PeachPied\WordPress\Standard;

if (!defined('PEACHPIE_VERSION'))
{
	die("This plugin only works on .NET.");
}

WpLoader::AppStarted(new class extends WpApp
{
	/** Calls `add_filter`. */
	function AddFilter(string $tag, \System\Delegate $delegate, int $priority, int $accepted_args) : void
	{
		\add_filter($tag, $delegate, $priority, $accepted_args);
	}

	/** Calls `add_shortcode`. */
	function AddShortcode(string $tag, \System\Delegate $delegate) : void
	{
		\add_shortcode($tag, $delegate);
	}

	// Hooks and theme setup

	function AddNamedFilter(string $hookName, string $callback, int $priority, int $acceptedArgs) : void
	{
		\add_filter($hookName, $callback, $priority, $acceptedArgs);
	}

	function AddAction(string $hookName, string $callback, int $priority, int $acceptedArgs) : void
	{
		\add_action($hookName, $callback, $priority, $acceptedArgs);
	}

	function ApplyFilters(string $hookName, $value, ...$args)
	{
		return \apply_filters($hookName, $value, ...$args);
	}

	function DoAction(string $hookName, ...$args) : void
	{
		\do_action($hookName, ...$args);
	}

	function AddThemeSupport($feature, ...$args) : void
	{
		\add_theme_support($feature, ...$args);
	}

	function RegisterNavMenu($location, $description) : void
	{
		\register_nav_menu($location, $description);
	}

	function RegisterPostType($postType, $args) : void
	{
		\register_post_type($postType, $args);
	}

	function RegisterTaxonomy($taxonomy, $objectType, $args) : void
	{
		\register_taxonomy($taxonomy, $objectType, $args);
	}

	function RegisterScript($handle, $src, $deps, $ver, $args) : void
	{
		\wp_register_script($handle, $src, $deps, $ver, $args);
	}

	function RegisterStyle($handle, $src, ...$args) : void
	{
		\wp_register_style($handle, $src, ...$args);
	}

	function EnqueueScript(string $handle) : void
	{
		\wp_enqueue_script($handle);
	}

	function EnqueueStyle(string $handle) : void
	{
		\wp_enqueue_style($handle);
	}

	function GetOption(string $option)
	{
		return \get_option($option);
	}

	// Templates and navigation

	function GetHeader($name) : void
	{
		\get_header($name);
	}

	function GetFooter($name) : void
	{
		\get_footer($name);
	}

	function GetTemplatePart($slug, $name) : void
	{
		\get_template_part($slug, $name);
	}

	function WpHead() : void
	{
		\wp_head();
	}

	function WpFooter() : void
	{
		\wp_footer();
	}

	function BlogInfo($show) : void
	{
		\bloginfo($show);
	}

	function LanguageAttributes() : void
	{
		\language_attributes();
	}

	function BodyClass() : void
	{
		\body_class();
	}

	function IsFrontPage() : bool
	{
		return \is_front_page();
	}

	function PaginateLinks($args)
	{
		return \paginate_links($args);
	}

	function GetPageNumberLink($pagenum, $escape)
	{
		return \get_pagenum_link($pagenum, $escape);
	}

	function ThePostNavigation($args) : void
	{
		\the_post_navigation($args);
	}

	// Translation and formatting

	function Translate($text, string $domain)
	{
		return \__($text, $domain);
	}

	function EchoTranslation($text, $domain) : void
	{
		\_e($text, $domain);
	}

	function TranslateWithContext($text, $context)
	{
		return \_x($text, $context);
	}

	function TranslatePlural($single, $plural, $number, $domain)
	{
		return \_n($single, $plural, $number, $domain);
	}

	function TranslatePluralWithContext($single, $plural, $number, $context, $domain)
	{
		return \_nx($single, $plural, $number, $context, $domain);
	}

	function TranslateAttribute($text, $domain)
	{
		return \esc_attr__($text, $domain);
	}

	function TranslateHtml($text, $domain)
	{
		return \esc_html__($text, $domain);
	}

	function EchoTranslatedAttribute($text, $domain) : void
	{
		\esc_attr_e($text, $domain);
	}

	function EscAttr($text)
	{
		return \esc_attr($text);
	}

	function EscHtml($text)
	{
		return \esc_html($text);
	}

	function EscUrl($url)
	{
		return \esc_url($url);
	}

	function EscUrlRaw($url)
	{
		return \esc_url_raw($url);
	}

	function KsesPost($data)
	{
		return \wp_kses_post($data);
	}

	function SanitizeTitle($title)
	{
		return \sanitize_title($title);
	}

	function AutoParagraph($text)
	{
		return \wpautop($text);
	}

	function Texturize($text)
	{
		return \wptexturize($text);
	}

	// Media

	function GetPostThumbnailId()
	{
		return \get_post_thumbnail_id();
	}

	function HasPostThumbnail() : bool
	{
		return \has_post_thumbnail();
	}

	function GetThePostThumbnail($post, $size, $attr)
	{
		return \get_the_post_thumbnail($post, $size, $attr);
	}

	function GetAttachmentImage($attachmentId, $size, $icon, $attr)
	{
		return \wp_get_attachment_image($attachmentId, $size, $icon, $attr);
	}

	function GetAttachmentImageSizes($attachmentId, $size)
	{
		return \wp_get_attachment_image_sizes($attachmentId, $size);
	}

	function GetAttachmentImageSrc($attachmentId, $size)
	{
		return \wp_get_attachment_image_src($attachmentId, $size);
	}

	function GetAttachmentImageSrcset($attachmentId, $size)
	{
		return \wp_get_attachment_image_srcset($attachmentId, $size);
	}

	function GetAttachmentMetadata($attachmentId)
	{
		return \wp_get_attachment_metadata($attachmentId);
	}

	function UploadDir()
	{
		return \wp_upload_dir();
	}

	// Terms and taxonomies

	function GetTerm($term)
	{
		return \get_term($term);
	}

	function GetTermBy($field, $value, $taxonomy)
	{
		return \get_term_by($field, $value, $taxonomy);
	}

	function GetTermMeta($termId, $key, $single)
	{
		return \get_term_meta($termId, $key, $single);
	}

	function GetTerms($args, $deprecated)
	{
		return \get_terms($args, $deprecated);
	}

	function GetTheTerms($post, $taxonomy)
	{
		return \get_the_terms($post, $taxonomy);
	}

	function HasTerm($term, $taxonomy) : bool
	{
		return \has_term($term, $taxonomy);
	}

	function TaxonomyExists($taxonomy) : bool
	{
		return \taxonomy_exists($taxonomy);
	}

	function GetObjectTerms($objectIds, $taxonomies)
	{
		return \wp_get_object_terms($objectIds, $taxonomies);
	}

	// Comments

	function CommentId() : void
	{
		\comment_ID();
	}

	function CommentAuthor() : void
	{
		\comment_author();
	}

	function CommentClass() : void
	{
		\comment_class();
	}

	function CommentsOpen() : bool
	{
		return \comments_open();
	}

	function CommentsTemplate() : void
	{
		\comments_template();
	}

	function GetCommentDate($format)
	{
		return \get_comment_date($format);
	}

	function GetCommentMeta($commentId, $key, $single)
	{
		return \get_comment_meta($commentId, $key, $single);
	}

	function GetCommentsNumber()
	{
		return \get_comments_number();
	}

	// Posts and other WordPress functions

	function AbsInt($maybeint)
	{
		return \absint($maybeint);
	}

	function GetPermalink()
	{
		return \get_permalink();
	}

	function GetPost($post)
	{
		return \get_post($post);
	}

	function GetPostFormat()
	{
		return \get_post_format();
	}

	function GetPostPermalink($post)
	{
		return \get_post_permalink($post);
	}

	function GetQueriedObject()
	{
		return \get_queried_object();
	}

	function GetQueriedObjectId()
	{
		return \get_queried_object_id();
	}

	function GetStylesheetUri()
	{
		return \get_stylesheet_uri();
	}

	function GetTemplateDirectoryUri()
	{
		return \get_template_directory_uri();
	}

	function GetTheExcerpt()
	{
		return \get_the_excerpt();
	}

	function GetThePasswordForm()
	{
		return \get_the_password_form();
	}

	function GetTheTitle(...$args)
	{
		return \get_the_title(...$args);
	}

	function IsWpError($thing) : bool
	{
		return \is_wp_error($thing);
	}

	function PostClass(string $cssClass) : void
	{
		\post_class($cssClass);
	}

	function PostPasswordRequired() : bool
	{
		return \post_password_required();
	}

	function RemoveQueryArg($key, $query)
	{
		return \remove_query_arg($key, $query);
	}

	function Selected($selected, $current) : void
	{
		\selected($selected, $current);
	}

	function TheId() : void
	{
		\the_ID();
	}

	function TheContent() : void
	{
		\the_content();
	}

	function ThePermalink() : void
	{
		\the_permalink();
	}

	function TheTitle(string $before, string $after) : void
	{
		\the_title($before, $after);
	}

	function ResetQuery() : void
	{
		\wp_reset_query();
	}
});
