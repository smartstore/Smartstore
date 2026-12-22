// On document ready
jQuery(function () {
    let rtl = Smartstore.globalization !== undefined ? Smartstore.globalization.culture.isRTL : false,
        win = $(window),
        body = $(document.body);

    // Adjust PNotify global defaults
    if (typeof PNotify !== 'undefined') {
        // Status icons use the shared alert masks; button icons use our own classes.
        PNotify.styling.smartstore = $.extend({}, PNotify.styling.bootstrap3, {
            notice_icon: "",
            info_icon: "",
            success_icon: "",
            error_icon: "",
            closer: "pnotify-icon-close",
            pin_up: "pnotify-icon-pin",
            pin_down: "pnotify-icon-unpin"
        });

        var stack = {
            dir1: "up",
            dir2: rtl ? "right" : "left",
            push: "down",
            firstpos1: $('html').data('pnotify-firstpos1') || 0,
            firstpos2: $('html').data('pnotify-firstpos2') || 16,
            spacing1: 0,
            spacing2: 16,
            context: $("body")
        };
        PNotify.prototype.options = $.extend(PNotify.prototype.options, {
            styling: "smartstore",
            stack: stack,
            addclass: 'stack-bottom' + (rtl ? 'left' : 'right'),
            width: "500px",
            mobile: { swipe_dismiss: true, styling: true },
            animate_speed: 350,
            animate: {
                animate: true,
                in_class: "fadeInUp",
                out_class: "fadeOut" + (rtl ? 'Left' : 'Right')
            }
        });
    }

    // Adjust Popper global defaults
    if (Popper?.Defaults) {
        Popper.Defaults.modifiers.computeStyle.gpuAcceleration = false;
    }

    // Global notification subscriber
    if (window.EventBroker && window._ && typeof PNotify !== 'undefined') {
        EventBroker.subscribe("message", (_message, data) => {
            var opts = _.isString(data) ? { text: data } : data;
            if (opts.text) {
                opts.text = '<div class="ui-pnotify-text-inner">' + opts.text + '</div>';
            }
            
            new PNotify(opts);
        });
    }

    // Confirm
    $(document).on('click', '.confirm', function () {
        const msg = $(this).data("confirm-message") || window.Res["Admin.Common.AskToProceed"];
        return confirm(msg);
    });

    // Floating toolbar toggles are optional direct children supplied by the caller.
    $(document).on('click', '.floating-toolbar > .floating-toolbar-toggle', function (e) {
        e.preventDefault();
        const toolbar = $(this).closest('.floating-toolbar');
        toolbar.toggleClass('collapsed');
        const collapsed = toolbar.hasClass('collapsed');
        toolbar.children('.floating-toolbar-toggle')
            .attr('aria-expanded', !collapsed)
            .attr('title', function () {
                return $(this).attr(collapsed ? 'data-expand-title' : 'data-collapse-title') || this.title;
            });
    });

    // Prevent (button) multiclick
    $(document).on('click', '.btn-prevent-multiclick', function (e) {
        let el = $(this);
        let containingForm = el.closest("form");

        if (containingForm.length) {
            el.prop('disabled', true);

            const submitEvent = new Event('submit', {
                bubbles: true,
                cancelable: true
            });
            const nativePrevented = !containingForm[0].dispatchEvent(submitEvent);

            // If native handlers (from captcha js) have NOT called preventDefault(), trigger jQuery.
            if (!nativePrevented) {
                containingForm.trigger('submit');
            }

            if (!containingForm.valid()) {
                el.prop('disabled', false);
            }
        }

        return true;
    });

    // Report validity for native form controls.
    let formWithNativeValidation = $("form.native-validation");
    if (formWithNativeValidation.length) {
        // TODO/INFO: (mh) This will not run in AJAX scenarios when forms are injected after page load.
        formWithNativeValidation.on("submit", function () {
            if (!formWithNativeValidation[0].checkValidity()) {
                formWithNativeValidation[0].reportValidity();
                return false;
            }
            return true;
        });
    }

    // Switch toggle
    $(document).on('click', 'label.switch', function (e) {
        if ($(this).children('input[type="checkbox"]').is('[readonly]')) {
            e.preventDefault();
        }
    });

    // Hacky fix for select2 not focusing search field on container open
    $(document).on('select2:open', function () {
        document.querySelector('.select2-container--open .select2-search__field').focus();
    });

    // Handle ajax notifications
    $(document)
        .ajaxSend(function (_e, _xhr, opts) {
            if (opts.data == null || opts.data == undefined) {
                opts.data = '';
            }
        })
        .ajaxSuccess(function (_e, xhr) {
            var msg = xhr.getResponseHeader('X-Message');
            if (msg) {
                displayNotification(base64Decode(msg), xhr.getResponseHeader('X-Message-Type'));
            }
        })
        .ajaxError(function (_e, xhr) {
            var msg = xhr.getResponseHeader('X-Message');
            if (msg) {
                displayNotification(base64Decode(msg), xhr.getResponseHeader('X-Message-Type'));
            }
            else {
                try {
                    var data = JSON.parse(xhr.responseText);
                    if (data.message) {
                        displayNotification(base64Decode(data.message), "error");
                    }
                }
                catch (ex) {
                    function tryStripHeaders(message) {
                        // Removes the annoying HEADERS part of message that
                        // DeveloperExceptionPageMiddleware adds to the output.
                        var idx = message?.indexOf("\r\nHEADERS\r\n=======");
                        if (idx === undefined || idx === -1) {
                            return message;
                        }
                        return message.substring(0, idx).trim();
                    }

                    displayNotification(tryStripHeaders(xhr.responseText), "error");
                }
            }
        });

    // .mf-dropdown (mobile friendly dropdown)
    (function () {
        $('.mf-dropdown').each((_, el) => {
            var elLabel = $('> .btn [data-bind]', el);
            if (elLabel.length == 0 || elLabel.text().length > 0)
                return;

            var sel = $('select > option:selected', el).text() || $('select > option', el).first().text();
            elLabel.text(sel);
        });

        body.on('mouseenter mouseleave mousedown change', '.mf-dropdown > select', function (e) {
            let $btn = $(this).parent().find('> .btn');

            const blurButton = (e) => {
                $btn.removeClass('active focus');
            }

            if (e.type == "mouseenter") {
                $btn.addClass('hover');
            }
            else if (e.type == "mousedown") {
                $btn.addClass('active focus').removeClass('hover');
                _.delay(() => {
                    body.one('mousedown.mfdropdown touch.mfdropdown', blurButton);
                }, 50);
            }
            else if (e.type == "mouseleave") {
                $btn.removeClass('hover');
            }
            else if (e.type == "change") {
                $btn.removeClass('hover active focus');
                var elLabel = $btn.find('[data-bind]');
                elLabel.text(elLabel.data('bind') == 'value' ? $(this).val() : $('option:selected', this).text());
            }
        });
    })();


    // .dropdown-group (nested dropdowns) && .dropdown-hoverdrop (hover dropdowns)
    (function () {
        let currentDrop, closeTimeout;

        function positionSidebarSubmenu(group, menu) {
            const reference = group[0].getBoundingClientRect();
            const viewport = document.documentElement;
            menu.css('max-width', Math.max(0, viewport.clientWidth - 16));
            if (!menu.children('.sidebar-submenu-back').length) {
                $('<button>', { type: 'button', class: 'dropdown-item sidebar-submenu-back' })
                    .append($('<span>', { class: 'sidebar-submenu-back-icon', 'aria-hidden': 'true' }))
                    .append($('<span>').text(group.closest('#navbar').attr('data-submenu-back-label')))
                    .prependTo(menu);
            }

            const width = menu[0].offsetWidth;
            const fitsRight = reference.right + width <= viewport.clientWidth - 8;
            const fitsLeft = reference.left - width >= 8;
            const opensLeft = !fitsRight && fitsLeft;
            const overlaps = !fitsRight && !fitsLeft;
            menu.toggleClass('sidebar-submenu-overlap', overlaps);
            const left = opensLeft ? reference.left - width : Math.min(reference.right, viewport.clientWidth - width - 8);
            const top = Math.min(reference.top, viewport.clientHeight - menu[0].offsetHeight - 8);
            menu.css({
                position: 'fixed',
                left: Math.max(8, left),
                top: Math.max(8, top)
            });
            const slideSpace = opensLeft ? viewport.clientWidth - left - width - 8 : left - 8;
            const slideDistance = `min(var(--sidebar-menu-slide-distance, 16px), ${Math.max(0, slideSpace)}px)`;
            menu[0].style.setProperty('--sidebar-menu-slide-x', opensLeft ? slideDistance : `calc(-1 * ${slideDistance})`);
        }

        function showDrop(group, fn) {
            let menu = group.find('> .dropdown-menu');
            if (menu.length) {
                const inSidebar = group.closest('#navbar.navbar-sidebar').length > 0;
                clearTimeout(group.data('slideTimeout'));
                if (inSidebar) {
                    const movingParent = group.parents('.dropdown-menu').toArray()
                        .some(parent => getComputedStyle(parent).transform !== 'none');
                    if (movingParent) {
                        // A transformed parent establishes a temporary containing block for fixed flyouts.
                        group.data('slideTimeout', setTimeout(() => {
                            if (group.closest('.nav-item.dropdown').hasClass('show')) {
                                showDrop(group, fn);
                            }
                        }, 20));
                        return;
                    }
                    // Measure the untransformed box and set its final position before starting the slide.
                    positionSidebarSubmenu(group, menu);
                }
                else {
                    let popper = new Popper(group[0], menu[0], {
                        placement: (rtl ? 'left' : 'right') + '-start',
                        modifiers: {
                            computeStyle: { gpuAcceleration: false },
                        },
                        preventOverflow: {
                            boundariesElement: 'viewport'
                        }
                    });
                    group.data('popper', popper);
                }

                group.addClass('show').children('[aria-expanded]').attr('aria-expanded', 'true');
                menu.addClass('show');

                // Show any parent groups
                group.parents('.dropdown-group, .dropdown-group > .dropdown-menu').addClass('show');

                if (_.isFunction(fn)) fn();
            }
        }

        function closeDrop(group, fn) {
            group.find('.dropdown-group, .dropdown-menu').addBack().each(function () {
                const el = $(this);
                el.removeClass('show');

                if (el.is('.dropdown-group')) {
                    clearTimeout(el.data('slideTimeout'));
                    el.children('[aria-expanded]').attr('aria-expanded', 'false');
                    // Destroy and remove Popper instance
                    let popper = el.data('popper');
                    if (popper) {
                        popper.destroy();
                        el.removeData('popper');
                    }
                }
            });

            if (_.isFunction(fn)) fn();
        }

        function updateSidebarSubmenus() {
            $('#navbar.navbar-sidebar .dropdown-group.show').each(function () {
                const group = $(this);
                const parent = group.closest('.dropdown-menu')[0].getBoundingClientRect();
                const reference = this.getBoundingClientRect();
                if (reference.bottom <= parent.top || reference.top >= parent.bottom) {
                    closeDrop(group);
                }
                else {
                    positionSidebarSubmenu(group, group.children('.dropdown-menu'));
                }
            });
        }

        $(window).on('resize', () => requestAnimationFrame(updateSidebarSubmenus));
        document.addEventListener('scroll', function (e) {
            if ($(e.target).is('#navbar.navbar-sidebar .dropdown-menu, #navbar-menu')) {
                requestAnimationFrame(updateSidebarSubmenus);
            }
        }, true);

        window.showDrop = showDrop;
        window.closeDrop = closeDrop;

        function handleEnter(group) {
            clearTimeout(group.data('closeTimeout'));

            // Close all open dropdowns that are not ancestors or descendants
            $('.dropdown-group.show').each(function () {
                let openGroup = $(this);
                if (!$.contains(openGroup[0], group[0]) && !$.contains(group[0], openGroup[0])) {
                    closeDrop(openGroup);
                }
            });

            showDrop(group);
            currentSubGroup = group;
        }

        function handleLeave(group, leaveDelay) {
            clearTimeout(group.data('slideTimeout'));
            let closeTimeout = setTimeout(() => {
                // Ensure child dropdowns are also closed
                group.find('.dropdown-group.show').addBack().each(function () {
                    closeDrop($(this));
                });
            }, leaveDelay);

            group.data('closeTimeout', closeTimeout);
        }

        // Drop dropdown menus on hover
        $(document).on('mouseenter mouseleave', '.dropdown-hoverdrop', function (e) {
            const li = $(this);
            const a = $('> .dropdown-toggle', this);

            if (a.data("toggle") === 'dropdown')
                return;

            const afterClose = () => currentDrop = null;

            if (e.type == 'mouseenter') {
                if (currentDrop) {
                    clearTimeout(closeTimeout);
                    closeDrop(currentDrop, afterClose);
                }
                li.addClass('show').find('> .dropdown-menu').addClass('show');
                currentDrop = li;
            }
            else {
                li.removeClass('show');
                closeTimeout = setTimeout(() => closeDrop(li, afterClose), 250);
            }
        });

        // Handle nested dropdown menus
        $(document).on('mouseenter mouseleave click', '.dropdown-group', function (e) {
            let group = $(this);
            // On small sidebar layouts, opening on hover can place a flyout link under the pending click.
            // Require explicit activation, using the same Sass-defined tier as the sidebar styles.
            const mobileSidebar = group.closest('#navbar.navbar-sidebar').length > 0
                && ResponsiveBootstrapToolkit.is('xs');
            if (mobileSidebar && e.type !== 'click') {
                return;
            }
            let type;
            let leaveDelay = 250;

            if (e.type === 'click') {
                let item = $(e.target).closest('.dropdown-item');
                if (item.length && item.parent()[0] == this) {
                    // The simple main menu opens nested groups on hover. Once open, its category link must remain navigable.
                    if (group.is('.show') && group.closest('.megamenu-dropdown-container.simple').length) {
                        return;
                    }

                    type = $(this).is('.show') ? 'leave' : 'enter';
                    leaveDelay = 0;
                    item.trigger("blur");
                    e.preventDefault();
                    e.stopPropagation();
                    if (mobileSidebar && type === 'leave') {
                        closeDrop(group);
                        return;
                    }
                }
            }

            type = type || (e.type == 'mouseenter' ? 'enter' : 'leave');

            if (type === 'enter') {
                handleEnter(group);
            }
            else if (e.type == 'mouseleave') {
                // Close drop delayed to allow for mouse re-entry
                handleLeave(group, leaveDelay);
            }
        });
    })();

    // Text expander
    if ($.fn.textExpander) {
        // TODO: Remove `.more-less` after stored HtmlEditor content has been migrated.
        $('.text-expander, .more-less').textExpander();
    }

    // Observable scroll edge fades
    if ($.fn.scrollFade) {
        $('.scroll-fade-observable').scrollFade();
    }

    // Toggle grouped buttons
    $(document).on('mouseup', '.btn-group-toggle.unselectable > .btn', function (e) {
        let btn = $(this);
        let radio = btn.find('input:radio');

        if (radio.length && radio.prop('checked')) {
            e.preventDefault();
            e.stopPropagation();

            _.delay(function () {
                radio.prop('checked', false);
                btn.removeClass('active focus');
            }, 50);
        }
    });

    // State region dropdown
    $(document).on('change', '.country-selector', function () {
        var el = $(this);
        var selectedCountryId = el.val();
        var ddlStates = $(el.data("region-control-selector"));
        var ajaxUrl = el.data("states-ajax-url");

        if (!ajaxUrl || !ddlStates) {
            // // No data to load.
            return;
        }

        if (selectedCountryId == '0') {
            // No data to load.
            ddlStates.empty().val(null).trigger('change');
            return;
        }

        var addEmptyStateIfRequired = el.data("addemptystateifrequired");
        var addAsterisk = el.data("addasterisk");
        var selectedId = ddlStates.data('select-selected-id');
        var options = ddlStates.children('option');
        var firstOption = options.first();
        var hasOptionLabel = firstOption.length && (firstOption[0].attributes['value'] === undefined || firstOption.val().isEmpty());
        var initialLoad = options.length == 0 || (options.length == 1 && hasOptionLabel);

        $.ajax({
            cache: false,
            type: "GET",
            url: ajaxUrl,
            data: { "countryId": selectedCountryId, "addEmptyStateIfRequired": addEmptyStateIfRequired, "addAsterisk": addAsterisk },
            success: function (data) {
                if (data.error)
                    return;

                ddlStates.empty();

                if (hasOptionLabel) {
                    ddlStates.append(firstOption);
                }

                $.each(data, function (id, option) {
                    var selected = initialLoad && option.Value == selectedId;
                    ddlStates.append(new Option(option.Text, option.Value, selected, selected));
                });

                if (!initialLoad) {
                    ddlStates.val(null);
                }

                ddlStates.trigger('change');
            }
        });
    });

    // Paginator link to load content using AJAX.
    $(document).on('click', '.page-link', function (e) {
        const link = $(this);
        const url = link.attr('href');
        const contentTarget = link.closest('.pagination-container').data('target');

        if (!_.isEmpty(url) && !_.isEmpty(contentTarget)) {
            e.preventDefault();

            $.ajax({
                cache: false,
                type: "GET",
                url: url,
                success: function (response) {
                    const target = $(contentTarget);
                    target.html(response.content);
                    target.trigger('updated');
                    applyCommonPlugins(target);
                }
            });

            return false;
        }
    });

    // Waypoint / scroll top
    (function () {
        $(document).on('click', 'a.scrollto', function (e) {
            e.preventDefault();
            const href = $(this).attr('href');
            const target = href === '#' ? $('body') : $(href);
            const offset = $(this).data('offset') || 0;

            $(window).scrollTo(target, { offset: offset });
            return false;
        });

        var prevY;

        var throttledScroll = _.throttle(function (e) {
            var y = win.scrollTop();
            if (_.isNumber(prevY)) {
                // Show scroll button only when scrolled up
                if (y < prevY && y > 500) {
                    $('#scroll-top').addClass("in");
                }
                else {
                    $('#scroll-top').removeClass("in");
                }
            }

            prevY = y;
        }, 100);

        win.on("scroll", throttledScroll);
    })();

    // Toggle password visibility
    $(document).on('click', '.btn-toggle-pwd', function () {
        const $btn = $(this);
        const input = $btn.prev('.form-control')[0];
        if (input?.type == 'text') {
            input.type = 'password';
            if (typeof $btn.aria === 'function') {
                $btn.aria('pressed', 'false').aria('label', Res["Aria.Label.ShowPassword"]);
            }
        }
        else if (input?.type == 'password') {
            input.type = 'text';
            if (typeof $btn.aria === 'function') {
                $btn.aria('pressed', 'true').aria('label', Res["Aria.Label.HidePassword"]);
            }
        }

        // Refocus input
        input?.focus();
    });

    // Swap Popper x placement when RTL
    $(document).on('show.bs.dropdown', '.dropdown', (e) => {
        if (!rtl) {
            return;
        }

        let dropdown = $(e.currentTarget).find('> .dropdown-toggle, > [data-toggle=dropdown]').data('bs.dropdown');
        if (!dropdown) {
            return;
        }

        let popperConfig = dropdown._config.popperConfig;
        if (!popperConfig) {
            dropdown._config.popperConfig = popperConfig = {};
        }

        if (!popperConfig.placement) {
            let bsPlacement = dropdown._getPlacement();
            if (bsPlacement.endsWith('-start')) {
                bsPlacement = bsPlacement.replace('-start', '-end');
            }
            else if (bsPlacement.endsWith('-end')) {
                bsPlacement = bsPlacement.replace('-end', '-start');
            }

            popperConfig.placement = bsPlacement;
        }
    });

    // Fix Dropdown & Tooltip UI "collision" issues
    $(document).on('shown.bs.dropdown hidden.bs.dropdown', '.dropdown', (e) => {
        const $tooltip = $(e.currentTarget).find('> .tooltip-toggle, > [data-toggle=tooltip]');

        if ($tooltip.data('bs.tooltip')) {
            if (e.type === 'shown') {
                // Hide tooltip if dropdown is shown...
                $tooltip.tooltip('hide');
                // and disable it.
                $tooltip.tooltip('disable');
            }
            else {
                // Re-enable tooltip if dropdown is hidden.
                $tooltip.tooltip('enable');
            }
        }
    });

    // Modal stuff
    $(document).on('hide.bs.modal', '.modal', () => { body.addClass('modal-hiding'); });
    $(document).on('hidden.bs.modal', '.modal', () => { body.removeClass('modal-hiding'); });

    // Bootstrap Tooltip & Popover custom classes
    // TODO: Remove customization after BS4 has been updated to latest version or to BS5
    extendTipComponent($.fn.popover);
    extendTipComponent($.fn.tooltip);

    function extendTipComponent(component) {
        if (component) {
            var ctor = component.Constructor;
            $.extend(ctor.Default, { customClass: '' });

            var _show = ctor.prototype.show;
            ctor.prototype.show = function () {
                _show.apply(this);

                if (this.config.customClass) {
                    var tip = this.getTipElement();
                    $(tip).addClass(this.config.customClass);
                }
            };
        }
    }
});
