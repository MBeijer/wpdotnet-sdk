<?php
// WordPress only discovers top-level must-use plugins on its own.
require_once ABSPATH . 'vendor/roots/bedrock-autoloader/src/Autoloader.php';
new \Roots\Bedrock\Autoloader();
