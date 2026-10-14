
--
-- AccountLogin
--   by: Ken Cheung
--
































require "network";
require "math";
require "unicode";
require "table";

require "lib/lib_Callback2"
require "lib/lib_Tooltip"
require "lib/lib_ErrorDialog"

-- CONSTANTS
local FRAME = Component.GetFrame("AccountLogin");
local MOTD_REQUEST_PARAMS = { version = "VERSION_NUM" };

local MOVIE_FRAME		= Component.GetFrame("MovieFrame");
local SUBTITLES			= Component.GetWidget("Subtitles");
local SUBS_LINE1		= SUBTITLES:GetChild("line1");
local SUBS_LINE2		= SUBTITLES:GetChild("line2");
local MOVIE		 		= Component.GetWidget("Movie");
local INTRO_MOVIE		= Component.GetWidget("Intro");
local POST_CREATE_MOVIE = Component.GetWidget("PostCreateIntro")
local KEY_CATCHER 		= Component.GetWidget("keycatcher");
local ALERTS_GROUP		= Component.GetWidget("Alerts")
local ALERTS_TEXT 		= Component.GetWidget("AlertMsg")

local LOCKOUT_FRAME = Component.GetFrame("Lockout")

local CONFIRM_GROUP	= Component.GetWidget("Confirm_Group")

local OPTION_GROUP = Component.GetWidget("Option")

local ACCOUNT_INPUT;	-- see OnComponentLoad
local PASSWORD_INPUT;	-- see OnComponentLoad
--local CONFIRM_BUTTON	-- see OnComponentLoad
local PASSWORDRESET_INPUT

local PASSWORDRESET_GROUP = Component.GetWidget("PasswordResetGroup")
local PASSWORDRESET_BUTTON = Component.GetWidget("SubmitPasswordResetButton")
local PASSRESETFAIL_TEXT = Component.GetWidget("PassResetFailure")

local LOGIN_GROUP		= Component.GetWidget("LoginGroup");
local NEWACCOUNT_GROUP	= Component.GetWidget("AccountCreationGroup");
local NEWACCOUNT_FIELDS = {};	-- see InitializeAccountCreation()
local BIRTHDAY_INPUT = {}

local ACCOUNTCREATE_GROUP = Component.GetWidget("NewAccount_Group")
local ACCOUNTCREATE_NOTICE = Component.GetWidget("CreationNotice")

local WARNING_GROUP		= Component.GetWidget("WarningGroup")
local WARNING_TEXT		= Component.GetWidget("WarningText")
local LOGIN_NOTICE		= Component.GetWidget("LoginNotice")

local SOUND_BACK		= "Play_UI_Login_Back";
local SOUND_CLICK		= "Play_Click021";
local SOUND_CONFIRM		= "Play_UI_Login_Confirm";
local SOUND_KEYSTROKE	= "Play_UI_Login_Keystroke";
local SOUND_LOGIN		= "Play_UI_Login_Click";
local SOUND_ROLLOVER	= "Play_SFX_UI_AbilitySelect01_v4"

local LOGINFRAME = Component.GetFrame("AccountLogin");
local REMEMBER = Component.GetWidget("Checkbox_Remember");
local PW_REMEMBER = Component.GetWidget("Checkbox_PasswordRemember");
local DEV_OPTIONS = Component.GetWidget("Dev_Options");
local DEV_BUTTON = Component.GetWidget("Toggle_Dev_Button");
local LOOKING_GLASS = Component.GetWidget("LookingGlass");
local LOOKING_GLASS_BUTTON = Component.GetWidget("LookingGlass_Button");
local RED5MARK = Component.GetWidget("Red5Mark");

local w_NormalLoginGroup = Component.GetWidget("NormalLogin");
local w_TotpEntryGroup = Component.GetWidget("TotpEntry");
local w_InputTotp --= Component.GetWidget("InputTotp");
local w_SubmitTotp = Component.GetWidget("SubmitTotp");
local w_EmailTotpCode = Component.GetWidget("EmailTotpCode");
local w_TotpSupport = Component.GetWidget("TotpSupport");
local w_RememberAuth = Component.GetWidget("Totp_Remember")


local SUBMITACCOUNT_GROUP = Component.GetWidget("SubmitNewAccountButton")
local PASSWORDRESET_GROUP = Component.GetWidget("PasswordResetGroup")

local MAP = Component.GetWidget("Input_Map");
local MAP_LIST = {};
local RES_LIST = {};
local screenWidths = {1024, 1280, 1440, 1600, 1680, 1920};
local aspectRatios = {{4,3}, {16,10}, {16,9}};

local COUNTRY_INFO

-- Base window size of the account lockout prompt.
local c_BASE_ACCOUNT_HEIGHT = 180

local LOCKOUT = nil

local MODE_LOGIN = 1
local MODE_ACCOUNTCREATE = 2
local MODE_TWOFACTOR = 3
local MODE_PASSWORDRESET = 4
local MODE_LOGINDELAY = 5

local DEFAULT_SUB_DURATION = 3;

local c_IntroSubtitles = {["de"] =  true, ["fr"] = true, ["ru"] = true}

-- VARIABLES
local g_ActiveMode = nil
local g_HardwareCookieOverride = "";
local g_LastGoodResolution = 0;
local g_requestDevInterface = false;
local g_showmode = false;
local g_can_login = true;
local g_allow_relogin = false;
local g_pending_login = false;
local g_warning = false
local g_IsDev = false
local g_SkipPrecursor = false
local g_ShowLookingGlass = false
local g_InitFadeIn = false
local g_AuthSuccess = false
local cb_ClearSubtitles = nil
local g_cais_state = nil
local g_cais_expiration = nil
local g_character_limit = nil
local g_is_vip
local g_RequiresAutoLogin
local g_IntroMovie = "videos/IntroCG.ogv"


-- EVENTS
function OnComponentLoad(arg)
	local demoMode = tonumber(System.GetConfig("Demo", "DemoMode"));
	if (demoMode == 1) then
		g_showmode = true;
	end
	-- disable this if we are returning from a spectator
	System.PlaySound("Play_DisableSlowMoPlayback");

	if System.GetLocale() == "zh" then
		local SPLASH = Component.GetWidget("SplashArt")
		SPLASH:SetTexture("SplashZh")
       	g_IntroMovie = "videos/IntroCG-ZH.ogv"
	end

	-- set up all those text input fields
	ACCOUNT_INPUT = SetupTextInputField(Component.GetWidget("Normal_InputEmail"), {OnSubmit=OnSubmitAccount, OnTextChange=OnTextChange_Account, whitespace=false});
	PASSWORD_INPUT = SetupTextInputField(Component.GetWidget("Normal_InputPassword"), {OnSubmit=OnLoginPasswordSubmit, masked=true, ghost="****************"});
	PASSWORDRESET_INPUT = SetupTextInputField(Component.GetWidget("PasswordReset_InputEmail"), {OnSubmit=OnPasswordResetSubmit, OnTextChange=OnTextChange_PasswordReset, whitespace=false});
	w_InputTotp = SetupTextInputField(Component.GetWidget("InputTotp"), {OnSubmit=SubmitTotp, OnTextChange=OnTotpTextChanged, whitespace=false, align="center"});
	
	local gpuData = System.GetGpuDriverData();
	if System.IsUnderMinSpec() then
		WARNING_TEXT:SetText(Component.LookupText("UNDER_MIN_SPEC"));
		ToggleWarningPanel(true)
		g_warning = true
	elseif gpuData.driverOutdated then
		WARNING_TEXT:SetText(Component.LookupText("LOGIN_DRIVER_OUTDATED", gpuData.gpuVendor, gpuData.gpuName, gpuData.currentVersion, gpuData.latestVersion));
		ToggleWarningPanel(true)
		g_warning = true
	end
	g_allow_relogin = true;
		
	
	FRAME:SetParam("alpha", 0)
	OPTION_GROUP:SetParam("alpha", 0)
	
	SwitchLoginMode(MODE_LOGIN)

    -- Play into movie on first load, but wait another frame until we load the movies. There's other stuff that takes a bit to execute.
    if (arg.firstLoad) then
	    Callback2.FireAndForget(function() 
	        local playMovie = System.ShouldPlayIntroMovie();
	        if playMovie and MOVIE:Load("videos/RED5Logo.ogv", true) then
                -- Load BEFORE starting the movie or else we get a hitch
                LoadIntroMovie()

		        local volume = Component.GetSetting("Options", "AUDIO_VOLUME");
		        if (volume == nil) then
			        volume = 100
		        end
		        if (Component.GetSetting("Options", "MUTE") == true) then
			        MOVIE:SetMute(true);
		        end
		        MOVIE:Show();
		        MOVIE:SetVolume(volume);
		        MOVIE:Play(false);
		        System.SignalMovieStarted();
		        KEY_CATCHER:ListenForKey();		
	        else
		        OnIntroFinished();
	        end
        end, nil, 0.01)
    else
        -- Don't forget this. It'll continue the initialization.
		OnIntroFinished();
    end
end

function OnDevModeToggle(arg)
	if( g_showmode ) then
		if not HTTP.IsRequestPending() then
			DisplayErrorMessage(nil);
			local account = tostring(System.GetConfig("DEMO", "DemoAccount"));
			local password = tostring(System.GetConfig("DEMO", "DemoPassword"));
					
			-- set the credentials (used by subsequent calls)
			local err = System.RequestLogin(account, password, g_HardwareCookieOverride, false);
			--DisplayErrorMessage(Component.LookupText("AUTHENTICATING"));
			if (err) then
				OnAuthenticateFailure({message=err, status=0});
			else
				local url = System.GetOperatorSetting("clientapi_host").."/api/v2/characters/list"
				--log("List characters: "..url);
				if (not HTTP.IssueRequest(url, "GET", nil, OnDemoAccountLoginResponse)) then
					Component.PostMessage("AccountLogin:AccountLogin", "authfail", tostring({message="System Call RPC Failed",status=0}));
					log("RefreshCharacters failed!");
				end
			end
		end
	else
		if (g_requestDevInterface) then
			DisableDevMode()
		elseif (IsDevAccount()) then
			EnableDevMode()
		else
			DisableDevMode()
		end
	end
end

function DoMyConnect(devAccount)
	Component.GenerateEvent("MY_CONNECT",{
		devMode=devAccount,
		releaseMode=releaseMode, account=account,
		skip_precursor=g_SkipPrecursor,
		cais_state=g_cais_state,
		cais_expiration=g_cais_expiration,
		character_limit=g_character_limit,
		is_vip = g_is_vip,
		never_log_out = g_RequiresAutoLogin
	});
end

function OnDemoAccountLoginResponse( resp, err )
	if (resp) then
		local devAccount = false;
		local releaseMode = true;
		--log("1")-->?
		System.PlaySound(SOUND_LOGIN);
		DoMyConnect(devAccount)
	else
		Component.PostMessage("AccountLogin:AccountLogin", "authfail", tostring(err));
	end
end

local Period = 0.1;
local cnt = 0;
function testFunc()
	--local TEST = Component.GetWidget("test");
	local TEST = LOGINFRAME;
	local max = math.ceil(1/Period);
	if (TEST:GetChildCount() > 3+max) then
		local oldChild = TEST:GetChild(3+1);
		--local oldChild = TEST:GetChild("dw"..(cnt-max));
		Component.RemoveWidget(oldChild);
	end
	
	cnt = cnt + 1;
	local name = "dw"..cnt;
	local CHILD = Component.CreateWidget("test", TEST);
	local size = math.random(20)+5;
	local x = math.random(100);
	local y = math.random(100);
	CHILD:SetDims("width:"..(size).."%; height:"..(size).."%; center-y:"..(y).."%; center-x:"..(x).."%");
	CHILD:GetChild(1):SetParam("exposure", 1.0);
	CHILD:GetChild(1):ParamTo("exposure", 0, 1.0);
	CHILD:GetChild(1):ParamTo("alpha", 0, 1.0);
	CHILD:GetChild(1):SetParam("tint", "FF0000");
	
	callback(testFunc, 0, Period);
end

function LoadIntroMovie()
	local locale = System.GetLocale()
	local subtitles = nil
	if c_IntroSubtitles[locale] then
		subtitles = "./videos/IntroCG_"..tostring(locale)..".srt"
	end
	INTRO_MOVIE:Load(g_IntroMovie, true, subtitles)
end

function PlayIntroMovie()
	System.PlaySound("Stop_SpecialEventMusic_LoginScreen_for_WatchIntroButton");
	if( not INTRO_MOVIE:IsLoaded() ) then
		LoadIntroMovie()
	end
	if( INTRO_MOVIE:IsLoaded() ) then
		ClearSubtitles()
		local volume = Component.GetSetting("Options", "AUDIO_VOLUME");
		if (volume == nil) then
			volume = 100
		end
		if (Component.GetSetting("Options", "MUTE") == true) then
			INTRO_MOVIE:SetMute(true);
		end
		INTRO_MOVIE:SetVolume(volume);
		MOVIE_FRAME:Show(true);
		INTRO_MOVIE:Show(true);
		INTRO_MOVIE:Play(false);
		System.SignalMovieStarted();
		KEY_CATCHER:StopListening();
		callback( function()
			KEY_CATCHER:ListenForKey();
		end, nil, 2);
		return true;
	end
	return false
end

function PlayPostCreateMovie()
	System.PlaySound("Stop_SpecialEventMusic_LoginScreen_for_WatchIntroButton");
	if( not POST_CREATE_MOVIE:IsLoaded() ) then
		local locale =System.GetLocale()
		local video = "videos/PostCreate.ogv"
		if locale == "zh" then
			video = "videos/PostCreateZH.ogv"
		end
		POST_CREATE_MOVIE:Load(video, true, "./videos/PostCreate_"..locale..".srt")
	end
	if( POST_CREATE_MOVIE:IsLoaded() ) then
		ClearSubtitles()
		local volume = Component.GetSetting("Options", "AUDIO_VOLUME");
		if (volume == nil) then
			volume = 100
		end
		if (Component.GetSetting("Options", "MUTE") == true) then
			POST_CREATE_MOVIE:SetMute(true);
		end
		POST_CREATE_MOVIE:SetVolume(volume);
		MOVIE_FRAME:Show(true);
		POST_CREATE_MOVIE:Show(true);
		POST_CREATE_MOVIE:Play(false) 
		System.SignalMovieStarted();
		KEY_CATCHER:StopListening();
		callback( function()
			KEY_CATCHER:ListenForKey();
		end, nil, 2);
		return true;
	end
	return false
end

function OnLogoFinished()
	System.SignalMovieFinished();
	MOVIE:Unload();
	MOVIE:Show(false);
	
	if not PlayIntroMovie() then
		OnDisplayLogin();
		
		ShowModeSetup();
		-- play login sound
		System.PlaySound("Play_SpecialEventMusic_LoginScreen");
		
		KEY_CATCHER:StopListening();
	end
end

function OnIntroFinished(args)
	KEY_CATCHER:StopListening();
	ClearSubtitles();
	System.SignalMovieFinished();
	INTRO_MOVIE:Unload();
	INTRO_MOVIE:Hide();
	MOVIE_FRAME:Hide();
	
	OnDisplayLogin();
	
	ShowModeSetup();
	-- play login sound
	System.PlaySound("Play_SpecialEventMusic_LoginScreen");
end

function OnMovieFinished()
	if( MOVIE:IsVisible() )then
		OnLogoFinished();
	elseif(INTRO_MOVIE:IsVisible())then
		OnIntroFinished();
	elseif POST_CREATE_MOVIE:IsVisible() then
		OnPostCreateIntroFinished()
	end
end

function OnPostCreateIntroFinished(args)
	KEY_CATCHER:StopListening()
	ClearSubtitles();
	System.SignalMovieFinished()

	POST_CREATE_MOVIE:Unload()
	POST_CREATE_MOVIE:Hide()
	MOVIE_FRAME:Hide()

	Component.PostMessage("ZoneSelection:Main", "postcreate_done")
end

function OnMovieSubtitle( args )
	if (args.line1) then
		SUBS_LINE1:SetText(args.line1);
	else
		SUBS_LINE1:SetText("");
	end
		
	if (args.line2) then
		SUBS_LINE2:SetText(args.line2);
	else
		SUBS_LINE2:SetText("");
	end
	
	local duration = args.duration or DEFAULT_SUB_DURATION;
	
	if (cb_ClearSubtitles) then
		cancel_callback(cb_ClearSubtitles);
	end
	
	cb_ClearSubtitles = callback(ClearSubtitles, nil, duration);
end

function ClearSubtitles()
	SUBS_LINE1:SetText("");
	SUBS_LINE2:SetText("");

	cb_ClearSubtitles = nil;
end

function OnPreEnterGame()
	-- player is logging in to the game; stop the login music
end

function OnDisplayLogin( no_open )
	Component.PostMessage("LoginBackground:Main", "start");
	OPTION_GROUP:ParamTo("alpha", 1, 0.25)

	FRAME:SetFocus();
	
	InitMapList();
	
	local err = System.GetLastError();
	if (err) then
		ErrorDialog.Display(err, ErrorDialog.Hide)
		ErrorDialog.SetOptions({{label=Component.LookupText("CLOSE"), OnPress=ErrorDialog.Hide}})
	end
	if (not System.GetCvar("quickstate.step")) then
		if (System.GetArg("account")) then
			-- 1st bootup: load args into cVars
			for _, name in ipairs({"account", "pass", "char", "host", "server", "zone", "queue", "posX", "posY", "posZ", "aimX", "aimY"}) do
				local value = System.GetArg(name);
				-- Optional launch arguments are nil; native SetCvar rejects nil values.
				if value ~= nil then
					System.SetCvar("quickstate."..name, value, true);
				end
			end
			-- Prepare for quick authentication
			System.SetCvar("quickstate.step", "auth", true);
			-- Prevent in-game audio until player enters zone

			--[[
			local mode = "windowed";
			if (System.GetArg("fullscreen")) then
				mode = "fullscreen";
			end
			System.SetResolution(tonumber(System.GetArg("width")), tonumber(System.GetArg("height")), mode);
			--]]
		end
	else
		--System.SetCvar("quickstate.step", "N/A", true);
	end
	if (System.GetCvar("quickstate.step") == "auth") then
		ACCOUNT_INPUT:SetText(System.GetCvar("quickstate.account"));
		PASSWORD_INPUT:SetText(System.GetCvar("quickstate.pass"));
		if (IsDevAccount()) then
			EnableDevMode();
		end
		-- Prepare for quick log in
		if (System.GetArg("zone") or System.GetArg("queue")) then
			Component.GetFrame("SplashFrame"):Show(true);
			LOGINFRAME:Show(false);

			--System.SetCvar("quickstate.step", "char", true);
			System.SetCvar("quickstate.step", "zone", true);
		else
			-- this is only a partial login; hide splashscreen so player can complete process
			System.SetCvar("quickstate.step", "N/A", true);
			HideSplash();
		end
		OnLogin();
	else
		-- wait a frame for textures to load before hiding splash screen
		callback(HideSplash, nil, 0.01);
	end

	if( not no_open ) then
		callback(OnOpen, 0, .1);
	end
end

-- handle which login mode we are in
function ModeCheck( resp, err )
	if( err ) then
		Component.PostMessage("AccountLogin:AccountLogin", "authfail", tostring(err));
		return
	end

	if( resp.create ) then
		--g_showmode = true;
	end
	
	if( not resp.login ) then
		--g_can_login = false;
	end
	
	ShowModeSetup();
end

function ShowModeSetup()
	if (g_showmode) then
		REMEMBER:Hide();
		PW_REMEMBER:Hide();
		DisableDevMode()
		System.SetRememberLogin(false);
	else
		REMEMBER:Show();
		PW_REMEMBER:Show();
		LOGIN_GROUP:Show(true);
	end
end

function HideSplash()
	Component.GetFrame("SplashFrame"):Show(false);
	LOGINFRAME:Show(true);
end

-- NOTE: copy-pasted from CharacterSelection.lua.
-- (Is there any other overlap in these files to make it worth decomping?)
function InitMapList()
	MAP_LIST = System.GetPreviewMapList();
	MAP:ClearItems();

	for i = 1, #MAP_LIST do
		--og(MAP_LIST[i].name.." "..MAP_LIST[i].zoneId);
		MAP:AddItem(MAP_LIST[i].name);
	end

	MAP:SetSelectedByIndex(1);
end

function OnLookingGlass(arg)
	local ZoneId = MAP_LIST[select(2, MAP:GetSelected())].zoneId
	System.GoLookingGlass(ZoneId);
end

function OnClose()
	DisplayErrorMessage(nil);
end

function OnOpen()
	Component.GenerateEvent("MY_WAITNG_SCREEN", {type="hide"});
	if not g_AuthSuccess then
		SwitchLoginMode(MODE_LOGIN)
	end
	-- check for automatic re-login
	local account, saved_pw = System.GetDefaultAccount();
	local oldCreds = System.GetCredentialsInfo();

	--[[if (oldCreds and g_allow_relogin) then
		local account = oldCreds.accountEmail;
		ACCOUNT_INPUT:SetText(account);
	else]]if (account ~= "" and System.GetRememberLogin()) then
		ACCOUNT_INPUT:SetText(account);
		PW_REMEMBER:SetCheck(saved_pw);
		REMEMBER:SetCheck(true);
		PW_REMEMBER:Enable(true)
		if (saved_pw) then
			--PASSWORD_INPUT.PROMPT:SetText("****************");
			PASSWORD_INPUT:ShowGhost(true)
		else
			PASSWORD_INPUT:ShowGhost(false)
		end
	else
		ACCOUNT_INPUT:SetText("");
		REMEMBER:SetCheck(false);
		PW_REMEMBER:SetCheck(false);
		PW_REMEMBER:Enable(false)
	end

	local passfill = System.GetArg("autofillpassword");
	if (passfill) then
		PASSWORD_INPUT:SetText(passfill);
	else
		PASSWORD_INPUT:SetText("");
	end
	
	if( g_showmode ) then
		REMEMBER:SetCheck(false);
		PW_REMEMBER:SetCheck(false);
		ACCOUNT_INPUT:SetText("");
		PASSWORD_INPUT:SetText("");
	end
	
	local devAccount = IsDevAccount();
	if (devAccount) then
		EnableDevMode()
	end

	--[[
	if (oldCreds and oldCreds.accountEmail ~= "" and g_allow_relogin) then--This is not working because it won't have the correct character_limit; temporarily removed
		warn("WILL NOT GET CORRECT CHARACTER INFO")
		--log("2")-->?
		--DoMyConnect(devAccount)
	else--]]
		ShowAlerts()
	--end
	
	
	g_allow_relogin = false; -- only do this once
	if not g_AuthSuccess then
		Component.PostMessage("LoginBackground:Main", "button_mode", "login");
	end
		
	-- Performed once
	if not g_InitFadeIn then
		FRAME:ParamTo("alpha", 1, 0.25, 0.15, "ease-in")
		Component.PostMessage("LoginBackground:Main", "fade-in")
		g_InitFadeIn = true
	end
end

function OnEvent(args)
	if (args.type == "authsuccess") then
		OnAuthenticateSuccess();
		ShowAlerts()
	elseif (args.type == "authfail") then
		OnAuthenticateFailure(jsontotable(args.data));
	elseif ( args.type == "mode" ) then
		--if args.data == "new_acc" then
		--	OnStartNewAccount()
		if args.data == "pass_reset" then
			OnResetPassword()
		elseif args.data == "totp_cancel" then
			CloseTotpDisplay()
		elseif args.data == "quit" then
			OnEscape()
		elseif args.data == "play_intro" then
			PlayIntroMovie();
		elseif args.data == "show_login" then
			--log("Showing login")
			g_AuthSuccess = false;
			OnDisplayLogin();
		elseif args.data == "play_postcreate" then
			if not PlayPostCreateMovie() then
				Component.PostMessage("ZoneSelection:Main", "postcreate_done")
			end
		elseif args.data == "unload_postcreate" then
			if POST_CREATE_MOVIE:IsLoaded() then
				POST_CREATE_MOVIE:Unload()
			end
		elseif args.data == "load_postcreate" then
			if not POST_CREATE_MOVIE:IsLoaded() then
				local locale =System.GetLocale()
				local video = "videos/PostCreate.ogv"
				if locale == "zh" then
					video = "videos/PostCreateZH.ogv"
				end
				POST_CREATE_MOVIE:Load(video, true, "./videos/PostCreate_"..locale..".srt")
			end
		end
	end
end

function ShowAlerts()
	local demoMode = tonumber(System.GetConfig("Demo", "DemoMode"));
	if demoMode == 1 then
		return
	end

	local url = System.GetOperatorSetting("clientapi_host").."/api/v1/login_alerts"
	if (not HTTP.IssueRequest(url, "GET", nil, OnAlertsResponse)) then
		warn("Unable to request login alerts")
	end
end

function OnAlertsResponse(resp, err)
	if resp then
		local alerts_text = ""
		for index, alert in ipairs(resp) do
			alerts_text = alerts_text.."* "..tostring(alert.message).."\n"
		end

		if alerts_text ~= "" then
			ALERTS_GROUP:Show()
			ALERTS_TEXT:SetText(alerts_text)
		else
			ALERTS_GROUP:Show(false)
		end
	end

	if err then
		warn("Alert request from client api returned this error:"..tostring(err))
	end
end

function OnSubmitAccount(arg)
	





	if( g_showmode ) then
		EXISTING_PASSWORD_INPUT:SetFocus(true);
	else
		PASSWORD_INPUT:SetFocus(true);
	end
	
end

function OnLoginPasswordSubmit(arg)
	





	System.PlaySound(SOUND_CONFIRM);
	OnLogin();
end

function OnPasswordResetSubmit(arg)
	local AccountEmail = arg.widget:GetText()
	System.PlaySound(SOUND_CONFIRM);
	RequestNewPassword(AccountEmail);
end

function OnCreateAccountSubmit(arg)
	System.PlaySound(SOUND_CONFIRM);
	CREATE_PASSWORD_INPUT1:SetFocus(true);
end


function OnCreatePasswordSubmit(arg)
	System.PlaySound(SOUND_CONFIRM);
	CREATE_PASSWORD_INPUT2:SetFocus(true);
end

function OnCreatePassword2Submit(arg)
	OnCreateShowAccount();
end


function OnVerificationGotFocus(args)
	args.widget:GetParent():GetChild(1):Hide()
end


function OnVerificationLostFocus(args)
	if args.widget:GetText() == "" then
		args.widget:GetParent():GetChild(1):Show()
	end
end


function GetReferralKey()
	local key1 = Component.GetWidget("VerificationKey1"):GetText()
	local key2 = Component.GetWidget("VerificationKey2"):GetText()
	local key3 = Component.GetWidget("VerificationKey3"):GetText()
	local key4 = Component.GetWidget("VerificationKey4"):GetText()

	return key1 .. key2 .. key3 .. key4
end

-- OPTIONS BUTTON
function Option_OnMouseDown(args)
	System.PlaySound(SOUND_CLICK);
	Component.GenerateEvent("MY_OPTIONS_TOGGLE", nil)
end


local first_try = false;
local requiresautologin_tryingtologin
function OnLogin()
	if g_pending_login then 
		return nil
	end
	if g_RequiresAutoLogin then
		requiresautologin_tryingtologin = true
		Component.GetFrame("RetryAuthLogin"):GetChild("button"):Disable()
		callback(function()
			if requiresautologin_tryingtologin then
				Component.GetFrame("RetryAuthLogin"):Show()
				Component.GetFrame("RetryAuthLogin"):GetChild("button"):Enable()
			end
		end,nil,5)
	end
	g_pending_login = true
	CONFIRM_GROUP:SetFocus();
	
	DisplayErrorMessage(nil);
	local account = ACCOUNT_INPUT:GetText();
	local password = PASSWORD_INPUT:GetText();
	local remember = REMEMBER:GetCheck();
	local pw_remember = PW_REMEMBER:GetCheck();
	
	if( g_showmode ) then
		remember = false
		pw_remember = false;
		
		local devAccount = IsDevAccount();
		if( devAccount ) then
			EnableDevMode()
		else
			DisableDevMode()
		end
	end
	
	first_try = true;
	System.SetRememberLogin(remember)
	local err = System.RequestLogin(account, password, g_HardwareCookieOverride, pw_remember);
	if (err) then
		OnAuthenticateFailure({message=err, status=0});
		return;
	end
	
	System.PlaySound(SOUND_LOGIN);
	Component.GenerateEvent("MY_WAITNG_SCREEN", {type="show", delay=0.5});
end

function OnLoginResponse( args )
	--log("OnLoginResponse: "..tostring(args))
	requiresautologin_tryingtologin = false;
	g_cais_state = args.state
	g_cais_expiration = args.expires_at
	g_character_limit = args.character_limit
	g_is_vip = args.is_vip
	if( first_try and args.error and args.data == "ERR_INVALID_TIMESTAMP")then
		log("retrying login with new timesync data");
		-- system clock may have been off. we should not be resync'd with the Date header so try again
		local account = ACCOUNT_INPUT:GetText();
		local password = PASSWORD_INPUT:GetText();
		local remember = PW_REMEMBER:GetCheck();
		
		if(System.RequestLogin(account, password, g_HardwareCookieOverride, remember)) then
			error("failed to repost same request??");
		end
		first_try = false;
		return;
	end
	OnAuthenticateFinished(args);
end

function PromptForTotp()
	ToggleFocusGroups(MODE_TWOFACTOR)
	w_NormalLoginGroup:Show(false, 0.2);
	w_NormalLoginGroup:ParamTo("alpha", 0, 0.2)
	w_TotpEntryGroup:Show(true, 0.2);
	w_TotpEntryGroup:ParamTo("alpha", 1, 0.2, 0.2)
	w_InputTotp:SetText("");
	callback(function() w_InputTotp:SetFocus(); end, nil, 0.25)
	w_RememberAuth:SetCheck(true);
	w_EmailTotpCode:SetTextKey("EMAIL_TOTP_CODE");
	w_EmailTotpCode:Enable()
	w_SubmitTotp:Disable()
	Component.PostMessage("LoginBackground:Main", "button_mode", "login_totp")
end

function CloseTotpDisplay()
	w_TotpEntryGroup:Show(false, 0.2);
	w_TotpEntryGroup:ParamTo("alpha", 0, 0.2)
	w_NormalLoginGroup:Show(true, 0.2);
	w_NormalLoginGroup:ParamTo("alpha", 1, 0.2, 0.2)
end

function OnTotpTextChanged(args)
	if (unicode.len(w_InputTotp:GetText()) >= 6) then
		w_SubmitTotp:Enable()
	else
		w_SubmitTotp:Disable()
	end
end

local g_TotpSubmissionPending = false;
function SubmitTotp()
	if (not g_TotpSubmissionPending and unicode.len(w_InputTotp:GetText()) >= 6) then
		-- download the cookie using the TOTP code
		DownloadCookie(w_InputTotp:GetText());
	end
end

function DownloadCookie(totp)
	local url = System.GetOperatorSetting("clientapi_host").."/api/v2/accounts/get_cookie?totp="..totp;
	--og(tostring(args).." to "..url);
	if (not HTTP.IssueRequest(url, "post", {}, OnCookieComplete, true ) ) then
		warn("Could not post request to create account");
		return;
	end
	g_TotpSubmissionPending = true;
end

function OnCookieComplete(data, err)
	g_TotpSubmissionPending = false;
	if (data and data.cookie) then
		-- hide TOTP screen
		CloseTotpDisplay()
		
		-- save the hardware cookie
		local remember = w_RememberAuth:GetCheck();
		REMEMBER:SetCheck(remember);
		System.SetHardwareCookie(data.cookie, remember);
		System.SetRememberLogin(remember);
		g_HardwareCookieOverride = data.cookie;
		
		-- try to login again
		OnLogin();
	else
		-- INVALID TOTP code
		ErrorDialog.Display(Component.LookupText("LOGIN_INVALID_TOTP_ERR"), ErrorDialog.Hide)
		ErrorDialog.SetOptions({{label=Component.LookupText("CLOSE"), OnPress=ErrorDialog.Hide}})
	end
end

function EmailTotp()
	-- disable the email button
	w_EmailTotpCode:Disable();
	
	local url = System.GetOperatorSetting("clientapi_host").."/api/v2/accounts/email_totp";
	if (not HTTP.IssueRequest(url, "post", {}, OnEmailComplete, true ) ) then
		warn("Could not post request to create account");
		return;
	end
end

function OnEmailComplete(data, err)
	if err then
		-- re-enable the button
		w_EmailTotpCode:Enable();
		w_EmailTotpCode:SetTextKey("EMAIL_TOTP_CODE");
		DisplayErrorMessage(err.message);
	else
		-- change text to "Check your email"
		w_EmailTotpCode:SetTextKey("LOGIN_CHECKEMAIL");
	end
end

function TotpSupport()
	System.PopUrl(System.GetOperatorSetting("frontend_host").."/support");
end

function OnAuthenticateFinished(args)
	Component.GenerateEvent("MY_WAITNG_SCREEN", {type="hide"});
	
	if (args.error) then
		if (args.data == "ERR_CHANGE_PASSWORD") then
			-- FIXME: do we want some special handling for this?
			DisplayErrorMessage(Component.LookupText("LOGIN_"..args.data));
		elseif (args.data == "ERR_INVALID_COOKIE") then
			PromptForTotp();
		elseif (args.data == "ERR_HAVE_A_COOKIE") then
			-- sent for the first device an account logs into (so new accounts don't have to go through the TOTP step)
			g_pending_login = false
			DownloadCookie("000000");
		elseif (args.data == "ERR_EARLY_ACCESS_ONLY") then
			ShowLockoutPrompt()
		elseif (args.data == "ERR_ACCOUNT_LOCKED") then
			ShowAccountLockedPrompt()
		elseif (args.data == "ERR_STEAM_ID_LINK") then
			DisplayErrorMessage(nil);
			OnDisplayLogin();
		else
			OnDisplayLogin();
			warn(tostring(args))--log unhandled errors
			DisplayErrorMessage(Component.LookupText("LOGIN_"..tostring(args.data)));
		end

		if args.data ~= "ERR_EARLY_ACCESS_ONLY" and args.data ~= "ERR_STEAM_ID_LINK" then
			ACCOUNT_INPUT:FlashError()
			PASSWORD_INPUT:FlashError()
		end
		

	elseif (args.can_login) then
		g_IsDev = args.is_dev
		g_SkipPrecursor = args.skip_precursor
		if args.steam_auth_prompt then
			ShowSteamPrompt()
		else
			local releaseMode = not(g_IsDev and g_requestDevInterface);
			g_AuthSuccess = true;

		--log("3")-->?
			DoMyConnect(g_IsDev)
		end
	end

	callback(function() 
		g_pending_login = false
	end, nil, 1)
end

function InitializeLockoutPrompt()
	LOCKOUT = {GROUP=Component.GetWidget("LockoutGroup")}
	LOCKOUT.BODY = LOCKOUT.GROUP:GetChild("Body")

	LOCKOUT_FRAME:BindEvent("OnEscape", function()
		LOCKOUT_FRAME:ParamTo("alpha", 0, .15, "smooth")
		LOCKOUT_FRAME:Hide(true, .15)
	end)

	LOCKOUT_FRAME:BindEvent("OnClose", function()
		System.Logout()
	end)
end

function InitializeSteamGroup()
	LOCKOUT.STEAM_GROUP = {GROUP=Component.CreateWidget("SteamPromptPrint", LOCKOUT.BODY)}

	LOCKOUT.STEAM_GROUP.CONFIRM = Component.GetWidget("SteamConfirm")

	LOCKOUT.STEAM_GROUP.CONFIRM:BindEvent("OnSubmit", function()
		LOCKOUT_FRAME:ParamTo("alpha", 0, .15, "smooth")
		LOCKOUT_FRAME:Hide(true, .15)

		--log("4")-->?
		local releaseMode = not(g_IsDev and g_requestDevInterface);

		DoMyConnect(g_IsDev)

		HTTP.IssueRequest(System.GetOperatorSetting("clientapi_host").."/api/v2/accounts/link_steam_account", "POST", nil, function(args, err) 
			if err then 
				log(tostring(err)) 
			else

			end 
		end)
	end)

	LOCKOUT.STEAM_GROUP.CANCEL = Component.GetWidget("SteamCancel")

	LOCKOUT.STEAM_GROUP.CANCEL:BindEvent("OnSubmit", function()
		LOCKOUT_FRAME:ParamTo("alpha", 0, .15, "smooth")
		LOCKOUT_FRAME:Hide(true, .15)

		System.Logout()
	end)
end

function InitializeAccountGroup()
	LOCKOUT.ACCOUNT_GROUP = {GROUP=Component.CreateWidget("AccountPrint", LOCKOUT.BODY)}

	LOCKOUT.ACCOUNT_GROUP.TEXT = Component.GetWidget("AccountText")

	LOCKOUT.ACCOUNT_GROUP.CONFIRM = Component.GetWidget("AccountConfirm")

	LOCKOUT.ACCOUNT_GROUP.CONFIRM:BindEvent("OnSubmit", function()
		LOCKOUT_FRAME:ParamTo("alpha", 0, .15, "smooth")
		LOCKOUT_FRAME:Hide(true, .15)
	end)
end

function InitializeLockoutGroup()
	LOCKOUT.LOCK_GROUP = {GROUP=Component.CreateWidget("LockoutPrint", LOCKOUT.BODY)}
	LOCKOUT.LOCK_GROUP.BUTTON = Component.GetWidget("BackButton")

	LOCKOUT.LOCK_GROUP.BUTTON:BindEvent("OnSubmit", function()
		LOCKOUT_FRAME:ParamTo("alpha", 0, .15, "smooth")
		LOCKOUT_FRAME:Hide(true, .15)
	end)

	LOCKOUT.LOCK_GROUP.TEXT = Component.GetWidget("Link")

	LOCKOUT.LOCK_GROUP.FOCUS = LOCKOUT.LOCK_GROUP.TEXT:GetChild("Focus")
	LOCKOUT.LOCK_GROUP.FOCUS:BindEvent("OnMouseDown", function()
		System.PopUrl(LOCKOUT.LOCK_GROUP.TEXT:GetText())
	end)
end

function ShowAccountLockedPrompt()
	if not LOCKOUT then
		InitializeLockoutPrompt()
		InitializeAccountGroup()
	else
		if LOCKOUT.LOCK_GROUP then
			LOCKOUT.LOCK_GROUP.GROUP:Hide()
		end

		if LOCKOUT.STEAM_GROUP then
			LOCKOUT.STEAM_GROUP.GROUP:Hide()
		end

		if LOCKOUT.ACCOUNT_GROUP then
			LOCKOUT.ACCOUNT_GROUP.GROUP:Show()
		else
			InitializeAccountGroup()
		end
	end

	LOCKOUT_FRAME:Show()
	LOCKOUT_FRAME:ParamTo("alpha", 1, .15, "smooth")

	local text_dims = LOCKOUT.ACCOUNT_GROUP.TEXT:GetTextDims()

	LOCKOUT.GROUP:SetDims("height:" .. c_BASE_ACCOUNT_HEIGHT+text_dims.height .. "; center-x:_")
end

function ShowSteamPrompt()
	if not LOCKOUT then
		InitializeLockoutPrompt()
		InitializeSteamGroup()
	else
		if LOCKOUT.LOCK_GROUP then
			LOCKOUT.LOCK_GROUP.GROUP:Hide()
		end

		if LOCKOUT.ACCOUNT_GROUP then
			LOCKOUT.ACCOUNT_GROUP.GROUP:Hide()
		end

		if LOCKOUT.STEAM_GROUP then
			LOCKOUT.STEAM_GROUP.GROUP:Show()
		else
			InitializeSteamGroup()
		end
	end

	LOCKOUT_FRAME:Show()
	LOCKOUT_FRAME:ParamTo("alpha", 1, .15, "smooth")

	LOCKOUT.GROUP:SetDims("height:250; center-x:_")
end

function ShowLockoutPrompt()
	if not LOCKOUT then
		InitializeLockoutPrompt()
		InitializeLockoutGroup()
	else
		if LOCKOUT.LOCK_GROUP then
			LOCKOUT.LOCK_GROUP.GROUP:Show()
		else
			InitializeLockoutGroup()
		end

		if LOCKOUT.ACCOUNT_GROUP then
			LOCKOUT.ACCOUNT_GROUP.GROUP:Hide()
		end

		if LOCKOUT.STEAM_GROUP then
			LOCKOUT.STEAM_GROUP.GROUP:Hide()
		end
	end

	LOCKOUT.GROUP:SetDims("height:375; center-x:_")

	LOCKOUT_FRAME:Show()
	LOCKOUT_FRAME:ParamTo("alpha", 1, .15, "smooth")
end

function OnCreateShowAccount()
	if not HTTP.IsRequestPending() then
		DisplayErrorMessage(nil);
		local args = {
			email				= NEWACCOUNT_FIELDS.EMAIL:GetText(),
			password			= NEWACCOUNT_FIELDS.PASSWORD:GetText(),
			confirm_password	= NEWACCOUNT_FIELDS.PASSWORD2:GetText(),
		};

		local url = System.GetOperatorSetting("frontend_host").."/game/accounts/create.json";
		if (not HTTP.IssueRequest(url, "post", args, HandleCreateAccountRequest ) ) then
			warn("Could not post request to create account");
			return;
		end
		Component.GenerateEvent("MY_WAITNG_SCREEN", {type="show"});
	end
end

function OnSubmitPasswordReset()
	local AccountEmail = PASSWORDRESET_INPUT:GetText()
	RequestNewPassword(AccountEmail)
end

function OnSubmitNewAccount()
	
	if not AccountCreation_ValidationCheck() then
		return
	end
	local date = System.GetDate("*t");
	
	local birth_day_val = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY:GetSelected())
	local birth_month_val = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH:GetSelected())
	local birth_year_val = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.YEAR:GetSelected())
	
	local MINIMUM_AGE_REQ = 13;
	local years_age = (date.year - birth_year_val) + (date.month - birth_month_val)/12 + (date.day - birth_day_val)/32;
	local ValidBirthdate = years_age > MINIMUM_AGE_REQ
	if( not ValidBirthdate ) then
		log("too young")
		if( not g_showmode )then
			Component.SaveSetting( "account_creation_locked", System.GetLocalUnixTime() );
		end
		ACCOUNTCREATE_GROUP:Disable();
		ACCOUNTCREATE_GROUP:BindEvent("OnMouseEnter",
										function()
											Tooltip.Show(Component.LookupText("LOGIN_NEW_ACCOUNT_LOCKED"));
										end);
		SwitchLoginMode(MODE_LOGIN);
		DisplayErrorMessage( Component.LookupText("ERR_AGE_REQUIREMENT_NOT_MET") )
		return
	end
	
	local args = {
		email			= NEWACCOUNT_FIELDS.EMAIL:GetText(),
		confirm_email	= NEWACCOUNT_FIELDS.EMAIL2:GetText(),
		password		= NEWACCOUNT_FIELDS.PASSWORD:GetText(),
		confirm_password = NEWACCOUNT_FIELDS.PASSWORD2:GetText(),
		--country		= country code?
		--birthday		= YYYY/MM/DD
		email_optin		= NEWACCOUNT_FIELDS.CONSENT:GetCheck(),
		referral_key	= GetReferralKey(),

	};
	
	if Steam.GetId() then
		args.steam_session_ticket = Steam.GetSessionTicketBase64();
		args.steam_user_id = Steam.GetId();
		args.steam_cdkey = Steam.GetCdKey();
	end

	local year = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.YEAR:GetSelected())
	local birth_month_val = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH:GetSelected())
	local birth_day_val = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY:GetSelected())
	local birth_year_str = g_Date.year - year + 1
	args.birthday = unicode.format("%s/%02d/%02d", birth_year_str, birth_month_val, birth_day_val);
	
	local REQUIRED_FIELDS = {
		NEWACCOUNT_FIELDS.EMAIL,
		NEWACCOUNT_FIELDS.EMAIL2,
		NEWACCOUNT_FIELDS.PASSWORD,
		NEWACCOUNT_FIELDS.PASSWORD2,
	}
	
	local AccountError = false
	for i,TIF in ipairs(REQUIRED_FIELDS) do
		if (TIF:GetText() == "") then
			DisplayErrorMessage(Component.LookupText("REQUIRED_FIELD"));
			AccountError = true
		end
	end
	if (args.email ~= args.confirm_email) then
		DisplayErrorMessage(Component.LookupText("ERR_EMAIL_MISMATCH"));
		NEWACCOUNT_FIELDS.EMAIL2:FlashError()
		AccountError = true
	end
	if (args.password ~= args.confirm_password) then
		DisplayErrorMessage(Component.LookupText("ERR_PASSWORD_MISMATCH"));
		NEWACCOUNT_FIELDS.PASSWORD2:FlashError()
		AccountError = true
	end
	
	local country_val = COUNTRY_INFO[select(2, NEWACCOUNT_FIELDS.COUNTRY.DROPDOWN:GetSelected())].code
	args.country = country_val;
	if (country_val == "") then
		DisplayErrorMessage(Component.LookupText("REQUIRED_FIELD"));
		AccountError = true
	end
	
	
	if AccountError then return false end
	

	local url = System.GetOperatorSetting("clientapi_host").."/api/v2/accounts";
	--og(tostring(args).." to "..url);

	SUBMITACCOUNT_GROUP:Disable()

	if (not HTTP.IssueRequest(url, "post",args, HandleCreateAccountRequest, true ) ) then
		warn("Could not post request to create account");
		return;
	end
end

function HandleCreateAccountRequest( resp, err )
	log("HandleCreateAccountRequest:\nresp="..tostring(resp))
	Component.GenerateEvent("MY_WAITNG_SCREEN", {type="false"})

	SUBMITACCOUNT_GROUP:Enable()

	if err then
		log(tostring(err))
		local errText = Component.LookupText("ERR_UNKNOWN")
		if err.data ~= nil and err.data.code ~= nil then
			errText = Component.LookupText(err.data.code)
		end
		
		ShowWarningNotice({widget=ACCOUNTCREATE_NOTICE, show=true, text=errText, tint="#FF0000", glow="10440000", flicker=true, fade=true, dur=6})
	else
		ACCOUNT_INPUT:SetText(NEWACCOUNT_FIELDS.EMAIL:GetText())
		PASSWORD_INPUT:SetText(NEWACCOUNT_FIELDS.PASSWORD:GetText())

		-- go back to login screen
		SwitchLoginMode(MODE_LOGIN)

		-- attempt auto log in
		OnLogin()
	end
end

function OnAuthenticateSuccess()
	DisplayErrorMessage(nil)
	DisableDevMode()
	SwitchLoginMode(nil)
	ToggleWarningPanel(false, true)

	if( g_showmode ) then
		if (NEWACCOUNT_FIELDS.EMAIL) then
			NEWACCOUNT_FIELDS.EMAIL:SetText("");
			NEWACCOUNT_FIELDS.EMAIL2:SetText("");
			NEWACCOUNT_FIELDS.PASSWORD:SetText("");
			NEWACCOUNT_FIELDS.PASSWORD2:SetText("");
		end
	end
end

function OnAuthenticateFailure(data)
	g_pending_login = false
	Component.GenerateEvent("MY_WAITNG_SCREEN", {type="hide"});
	warn(tostring(data));
	if (data.status == 403) then
		data.message = Component.LookupText("ERR_INCORRECT_USERPASS");
	end
	Component.PostMessage("ZoneSelection:Main", "authfail");
	SwitchLoginMode(MODE_LOGIN)
	DisplayErrorMessage(data.message);
	--ShowWarningNotice({show=true, text=data.message, tint="#EE0000", glow="10440000", flicker=true, fade=true})

	ACCOUNT_INPUT:FlashError()
	PASSWORD_INPUT:FlashError()
	PASSWORD_INPUT:SetText(""); -- clear the password
	HideSplash();
end

function OnToggleDev()
	g_ShowLookingGlass = not g_ShowLookingGlass
	if g_ShowLookingGlass then
		LOOKING_GLASS:Show(true)
		LOOKING_GLASS:ParamTo("alpha", 1, 0.1)
	else
		LOOKING_GLASS:Show(false, 0.1)
		LOOKING_GLASS:ParamTo("alpha", 0, 0.1)
	end
	System.PlaySound("Play_UI_Login_Keystroke")
end

-- Account Events
function OnTextChange_Account( tif, user )
	if (not IsDevAccount()) then
		DisableDevMode()
	else
		EnableDevMode()
	end
	
	-- any time the email changes, disable the remember checkbox
	if (user) then
		REMEMBER:SetCheck(false);
	end
end

local isResetEmailValid = false
function OnTextChange_PasswordReset( tif, user )
	local ValidEmail = isValidEmail(tif:GetText())
	if isResetEmailValid == ValidEmail then return nil end
	
	isResetEmailValid = ValidEmail
	if ValidEmail then
		PASSWORDRESET_BUTTON:Enable()
	elseif not ValidEmail then
		PASSWORDRESET_BUTTON:Disable()
	end

end



function OnRemember_Changed(args)
	if args.user then
		System.PlaySound(SOUND_CLICK);
		local is_checked = REMEMBER:GetCheck()
		if is_checked then
			System.SetRememberLogin(true);
		else
			System.SetRememberLogin(false)
			PW_REMEMBER:SetCheck(false, true);
		end
		PW_REMEMBER:Enable(is_checked)
	end
end



function OnPasswordRemember_Changed(args)
	if args.user then
		System.PlaySound(SOUND_CLICK);
		local is_checked = PW_REMEMBER:GetCheck()
		local account, saved_pw = System.GetDefaultAccount();
		if (is_checked and saved_pw) then
			--PASSWORD_INPUT.PROMPT:SetText("****************");
			PASSWORD_INPUT:ShowGhost(true)
		else
			if (not is_checked) then
				System.ClearSavedPassword(ACCOUNT_INPUT:GetText());
			end
			PASSWORD_INPUT:ShowGhost(false)
			--PASSWORD_INPUT.PROMPT:SetText(Component.LookupText(PASSWORD_INPUT.GROUP:GetTag()));
			PASSWORD_INPUT:SetFocus();
		end
	end
end



function EnableDevMode()
	g_requestDevInterface = true
	DEV_OPTIONS:Show(true)
	DEV_OPTIONS:ParamTo("alpha", 1, 0.2)
	DEV_OPTIONS:MoveTo("left:10", 0.2, "smooth")
end

function DisableDevMode()
	g_requestDevInterface = false
	LOOKING_GLASS:Show(false)
	DEV_OPTIONS:Show(false, 0.2)
	DEV_OPTIONS:ParamTo("alpha", 0, 0.2)
	DEV_OPTIONS:MoveTo("left:-30", 0.2, "smooth")
end

function IsDevAccount()
	local accountName = unicode.lower(ACCOUNT_INPUT:GetText());
	return (unicode.find(accountName, "@red5studios.com") ~= nil or
			unicode.find(accountName, "@red5specops.com") ~= nil or
			unicode.find(accountName, "@red5.test") ~= nil)
end

function OnErrorFeedback(args)
	ErrorDialog.Display(tostring(args.text), ErrorDialog.Hide);
	ErrorDialog.SetOptions({{label=Component.LookupText("CLOSE"), OnPress=ErrorDialog.Hide}});
	-- log error
	error(tostring(args));
end

function DisplayErrorMessage(text, args)
	if (text) then
		ShowWarningNotice({widget=LOGIN_NOTICE, show=true, text=text, tint="#FF0000", glow="10440000", flicker=true, fade=true})
		warn(text);
	else
		ShowWarningNotice({show=false})
	end
end

function SetLoginInputBoxFocus()
	-- has to be drawn to get focus
	local account, saved_pw = System.GetDefaultAccount();
	if account ~= "" and System.GetRememberLogin() then
		if not saved_pw then
			callback(function() PASSWORD_INPUT:SetFocus(); end, nil, 0.5)
		else
			callback(function() CONFIRM_GROUP:SetFocus(); end, nil, 0.5)
		end
	else
		callback(function() ACCOUNT_INPUT:SetFocus(); end, nil, 0.5)
	end
end

-- Quit Events
function OnEscape(args)
	if NEWACCOUNT_GROUP:IsVisible() then
		-- leave account creation
		SwitchLoginMode(MODE_LOGIN);
		
	elseif PASSWORDRESET_GROUP:IsVisible() then
		SwitchLoginMode(MODE_LOGIN);
		PASSWORDRESET_INPUT:SetText("")
	elseif not args then --args will only come from OnEscape event and not OnEscape() manual calls
		-- kill client if not from esacpe key
		System.Shutdown()
	end
end

-- Create Account Events
function OnStartNewAccount()
	if (not NEWACCOUNT_FIELDS.EMAIL) then
		InitializeAccountCreation();
	end
	
	System.PlaySound(SOUND_CLICK);
	--System.PopUrl(System.GetOperatorSetting("frontend_host").."/accounts/new");
	SwitchLoginMode(MODE_ACCOUNTCREATE);
end

function SwitchLoginMode(newMode)
	ToggleFocusGroups(newMode)

	local oldMode = g_ActiveMode
	g_ActiveMode = newMode
	if oldMode ~= newMode then
		DisplayErrorMessage(nil);
	end
	
	if oldMode == MODE_LOGIN then
		LOGIN_GROUP:Show(false, 0.2);
		LOGIN_GROUP:ParamTo("alpha", 0, 0.2);
	elseif oldMode == MODE_ACCOUNTCREATE then
		NEWACCOUNT_GROUP:Show(false, 0.2);
		NEWACCOUNT_GROUP:ParamTo("alpha", 0, 0.2);
	elseif oldMode == MODE_PASSWORDRESET then
		PASSWORDRESET_GROUP:Show(false, 0.2);
		PASSWORDRESET_GROUP:ParamTo("alpha", 0, 0.2);
	elseif oldMode == nil then
		-- Do Nothing
	end
	
	if newMode == MODE_LOGIN then
		LOGIN_GROUP:Show(true, 0.2);
		LOGIN_GROUP:ParamTo("alpha", 1, 0.2, 0.2);
		ToggleWarningPanel(g_warning, true)
		Component.PostMessage("LoginBackground:Main", "button_mode", "login")
		if g_requestDevInterface then
			EnableDevMode()
		end
		
		-- check if we should lock account creation
		ACCOUNTCREATE_GROUP:Enable();
		ACCOUNTCREATE_GROUP:BindEvent("OnMouseEnter", function() end)
		
		local lock_time = not g_showmode and Component.GetSetting("AccountLogin", "account_creation_locked")
		if( lock_time ) then
			local elapsed = System.GetElapsedUnixTime(lock_time);
			if( elapsed < 3600) then
				ACCOUNTCREATE_GROUP:Disable();
				ACCOUNTCREATE_GROUP:BindEvent("OnMouseEnter",
						function()
							Tooltip.Show("Account Creation Locked");
						end);
			else
				Component.SaveSetting( "account_creation_locked", nil );
			end
		end
	elseif newMode == MODE_ACCOUNTCREATE then
		NEWACCOUNT_FIELDS.EMAIL:SetText("");
		NEWACCOUNT_FIELDS.EMAIL:ShowMarker(false);
		NEWACCOUNT_FIELDS.EMAIL2:SetText("");
		NEWACCOUNT_FIELDS.EMAIL2:ShowMarker(false);
		NEWACCOUNT_FIELDS.PASSWORD:SetText("");
		NEWACCOUNT_FIELDS.PASSWORD:ShowMarker(false);
		NEWACCOUNT_FIELDS.PASSWORD2:SetText("");
		NEWACCOUNT_FIELDS.PASSWORD2:ShowMarker(false);
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.YEAR:SetSelectedByIndex(nil);
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH:SetSelectedByIndex(nil);
		ShowErrorRollout( NEWACCOUNT_FIELDS.BIRTHDAY.GROUP, false )
		NEWACCOUNT_FIELDS.COUNTRY.DROPDOWN:SetSelectedByIndex(nil);
		ShowErrorRollout( NEWACCOUNT_FIELDS.COUNTRY.GROUP, false )
		
		NEWACCOUNT_GROUP:Show(true, 0.2, 0.2);
		NEWACCOUNT_GROUP:ParamTo("alpha", 1, 0.2, 0.2);
		ToggleWarningPanel(false, true)
		ShowWarningNotice({show=false})
		Component.PostMessage("LoginBackground:Main", "button_mode", "acc_create")
	elseif newMode == MODE_PASSWORDRESET then
		PASSWORDRESET_GROUP:Show(true, 0.2);
		PASSWORDRESET_GROUP:ParamTo("alpha", 1, 0.2, 0.2);
		ToggleWarningPanel(false, true)
		PASSRESETFAIL_TEXT:SetParam("alpha", 0)
		ShowWarningNotice({show=false})
		w_EmailTotpCode:SetTextKey("EMAIL_TOTP_CODE")
		Component.PostMessage("LoginBackground:Main", "button_mode", "acc_reset")
	elseif newMode == nil then
		LOGIN_GROUP:Show(false, 0.2)
		LOGIN_GROUP:ParamTo("alpha", 0, 0.2)
		LOGINFRAME:Show(false, 0.2)
	end

    -- Do we need the background zone? Not if we're in character select mode (newMode == nil).
    local doLoadZone = newMode ~= nil;
    System.EnableBackgroundZone(doLoadZone);	
end

-- Reset Password Events
function OnResetPassword()
	System.PlaySound(SOUND_CLICK);
	--[[if System.GetLocale() == "zh" then--Users logging in through the 369 launcher will bypass the login screen and shouldn't be able to see the Forgot Password button
	System.PopUrl("https://accounts.destradna.com/password_reset/new")
	else]]
		SwitchLoginMode(MODE_PASSWORDRESET)
	--end
end

function OnKey( arg )
	local keycode = arg.widget:GetKeyCode();
	local mod = arg.widget:GetAlt();
	local click = (keycode == 256);
	local space = (keycode == 32);
	local esc = (keycode == 27) or mod;
	
	if( click or space or esc ) then
		OnMovieFinished();
	else
		KEY_CATCHER:ListenForKey();
	end
end

function InitializeAccountCreation()
	NEWACCOUNT_FIELDS.EMAIL = SetupTextInputField(Component.GetWidget("NewAccount_InputEmail"), {OnSubmit=testFunc, OnTextChange=AccountCreation_DynamicValidationCheck, whitespace=false});
	NEWACCOUNT_FIELDS.EMAIL2 = SetupTextInputField(Component.GetWidget("NewAccount_ConfirmEmail"), {OnSubmit=testFunc, OnTextChange=AccountCreation_DynamicValidationCheck, whitespace=false});
	NEWACCOUNT_FIELDS.PASSWORD = SetupTextInputField(Component.GetWidget("NewAccount_InputPassword"), {OnSubmit=testFunc, OnTextChange=AccountCreation_DynamicValidationCheck, masked=true});
	NEWACCOUNT_FIELDS.PASSWORD2 = SetupTextInputField(Component.GetWidget("NewAccount_ConfirmPassword"), {OnSubmit=testFunc, OnTextChange=AccountCreation_DynamicValidationCheck, masked=true});
	
	-- Birthday dropdowns
	NEWACCOUNT_FIELDS.BIRTHDAY = {GROUP=Component.GetWidget("NewAccount_Birthday")};
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS = {GROUP=NEWACCOUNT_FIELDS.BIRTHDAY.GROUP:GetChild("dropdowns")};
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH = NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.GROUP:GetChild("month")
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY = NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.GROUP:GetChild("day")
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.YEAR = NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.GROUP:GetChild("year")
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH:SetFocusable(true)
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY:SetFocusable(true)
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.YEAR:SetFocusable(true)
	-- space out the label/fields based on localization
	local DATE_FORMATS = {
		["en"]	= "MDY",
		["de"]	= "YMD",
		["fr"]	= "DMY",
		["ko"]	= "YMD",
		-- everywhere else is DMY by default
	}
	local format = DATE_FORMATS[System.GetLocale()] or "DMY";
	if (format == "YMD") then
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.GROUP:GetChild("year"):SetDims("right:100%-162; width:_");
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.GROUP:GetChild("month"):SetDims("right:100%-48; width:_");
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.GROUP:GetChild("day"):SetDims("right:100%; width:_");
	elseif (format == "DMY") then
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.GROUP:GetChild("day"):SetDims("right:100%-180; width:_");
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.GROUP:GetChild("month"):SetDims("right:100%-66; width:_");
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.GROUP:GetChild("year"):SetDims("right:100%; width:_");
	end
	NEWACCOUNT_FIELDS.BIRTHDAY.LABEL = NEWACCOUNT_FIELDS.BIRTHDAY.GROUP:GetChild("label");
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.GROUP:SetDims("left:"..(NEWACCOUNT_FIELDS.BIRTHDAY.LABEL:GetTextDims(false).width + 16).."; right:_");
	
	-- populate years
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.YEAR:SetTitle(Component.LookupText("BIRTH_YEAR"))
	g_Date = System.GetDate("*t")
	local this_year = g_Date.year;
	for i=0,this_year-1900 do	-- age range
		local year = this_year - i;
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.YEAR:AddItem(Component.LookupText("YEAR_DATE", tostring(year)));
	end
	
	-- populate months (key = MONTH_X)
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH:SetTitle(Component.LookupText("BIRTH_MONTH"))
	for i=1,12 do
		-- for the localization crawler:
		-- MONTH_1, MONTH_2, MONTH_3, MONTH_4, MONTH_5, MONTH_6, MONTH_7, MONTH_8, MONTH_9, MONTH_10, MONTH_11, MONTH_12
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH:AddItem(Component.LookupText("MONTH_"..i));
	end
	-- populate days
	local function PopulateDays(month, init)
		local days_exceptions = {["2"]=28, ["4"]=30, ["6"]=30, ["9"]=30, ["11"]=30};
		local birth_year_val = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.YEAR:GetSelected())
		if( birth_year_val%4 == 0 ) then
			days_exceptions["2"]=29;
		end
		
		local n = days_exceptions[tostring(month)] or 31;
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY:ClearItems();
		NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY:SetTitle(Component.LookupText("BIRTH_DAY"))
		for i=1,n do
			NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY:AddItem(Component.LookupText("DAY_OF_MONTH", i));
		end
		if init < n then
			NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY:SetSelectedByIndex(init)
		end
	end
	PopulateDays(0, 0);
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH:BindEvent("OnSelect", function()
		local month_idx = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH:GetSelected());
		local day_idx = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY:GetSelected());
		PopulateDays(month_idx, day_idx);
	end)
	
	NEWACCOUNT_FIELDS.BIRTHDAY = NEWACCOUNT_FIELDS.BIRTHDAY;
	
	NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.YEAR:BindEvent("OnSelect", function()
			local month_idx = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH:GetSelected())
			local day_idx = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY:GetSelected())
			local _,dayindex = day_
			PopulateDays(month_idx, day_idx);
		end)
	
	-- Countries dropdowns
	NEWACCOUNT_FIELDS.COUNTRY = {GROUP=Component.GetWidget("NewAccount_Country")};
	NEWACCOUNT_FIELDS.COUNTRY.DROPDOWN = NEWACCOUNT_FIELDS.COUNTRY.GROUP:GetChild("country")
	NEWACCOUNT_FIELDS.COUNTRY.DROPDOWN:SetTitle(Component.LookupText("LOGIN_COUNTRY"));
	NEWACCOUNT_FIELDS.COUNTRY.DROPDOWN:SetFocusable(true)
	local COUNTRY_CODES = {
		"US", "AF", "AL", "DZ", "AS", "AD", "AO", "AI", "AQ", "AG", "AR", "AM", "AW", "AU", "AT", "AZ", "BS", "BH", "BD", "BB", "BY",
		"BE", "BZ", "BJ", "BM", "BT", "BO", "BA", "BW", "BV", "BR", "IO", "BN", "BG", "BF", "BI", "KH", "CM", "CA", "CV", "KY",
		"CF", "TD", "CL", "CN", "CX", "CC", "CO", "KM", "CG", "CD", "CK", "CR", "CI", "HR", "CU", "CY", "CZ", "DK", "DJ", "DM",
		"DO", "TP", "EC", "EG", "SV", "GQ", "ER", "EE", "ET", "FK", "FO", "FJ", "FI", "FR", "FX", "GF", "PF", "TF", "GA", "GM",
		"GE", "DE", "GH", "GI", "GR", "GL", "GD", "GP", "GU", "GT", "GN", "GW", "GY", "HT", "HM", "VA", "HN", "HK", "HU", "IS",
		"IN", "ID", "IR", "IQ", "IE", "IL", "IT", "JM", "JP", "JO", "KZ", "KE", "KI", "KP", "KR", "KW", "KG", "LA", "LV", "LB",
		"LS", "LR", "LY", "LI", "LT", "LU", "MO", "MK", "MG", "MW", "MY", "MV", "ML", "MT", "MH", "MQ", "MR", "MU", "YT", "MX",
		"FM", "MD", "MC", "MN", "MS", "MA", "MZ", "MM", "NA", "NR", "NP", "NL", "AN", "NC", "NZ", "NI", "NE", "NG", "NU", "NF",
		"MP", "NO", "OM", "PK", "PW", "PA", "PG", "PY", "PE", "PH", "PN", "PL", "PT", "PR", "QA", "RE", "RO", "RU", "RW", "KN",
		"LC", "VC", "WS", "SM", "ST", "SA", "SN", "SC", "SL", "SG", "SK", "SI", "SB", "SO", "ZA", "GS", "ES", "LK", "SH", "PM",
		"SD", "SR", "SJ", "SZ", "SE", "CH", "SY", --[["TW",]] "TJ", "TZ", "TH", "TG", "TK", "TO", "TT", "TN", "TR", "TM", "TC", "TV",
		"UG", "UA", "AE", "GB", "UM", "UY", "UZ", "VU", "VE", "VN", "VG", "VI", "WF", "EH", "YE", "ZM", "ZW", "RS"
	};

	local COUNTRY_TEMP = {}
	COUNTRY_INFO = {}
	for i=1, #COUNTRY_CODES do
		local code = COUNTRY_CODES[i]
		COUNTRY_INFO[i] = {long=Component.LookupText("COUNTRY_"..code), code=code}
	end
	local str = Component.LookupText("SELECT_COUNTRY_BIAS") or ""
	local match = unicode.match(str, "%a%a")
	local found = {}
	while match do
		found[match] = true
		str = unicode.gsub(str, match, "")
		match = unicode.match(str, "%a%a")
	end
	table.sort(COUNTRY_INFO, function(a,b) 
		if found[a.code] ~= found[b.code] then
			return found[a.code]
		else
			return a.long < b.long
		end
	end)
	for i,info in ipairs(COUNTRY_INFO) do
		NEWACCOUNT_FIELDS.COUNTRY.DROPDOWN:AddItem(info.long);
	end
	
	-- Email consent
	NEWACCOUNT_FIELDS.CONSENT = Component.GetWidget("NewAccount_EmailConsent")
	NEWACCOUNT_FIELDS.CONSENT:SetFocusable(true)
	NEWACCOUNT_FIELDS.CONSENT:SetCheck(true)
end

function AccountCreation_DynamicValidationCheck()
	local Email1 = NEWACCOUNT_FIELDS.EMAIL:GetText()
	local Email2 = NEWACCOUNT_FIELDS.EMAIL2:GetText()
	
	local ValidEmails = ( isValidEmail(Email1) and isValidEmail(Email2) )
	
	NEWACCOUNT_FIELDS.EMAIL2:ShowErrorRollout(Email1 ~= "" and Email2 ~= "" and Email1 == Email2 and not ValidEmails, Component.LookupText("LOGIN_EMAILSDONOTMATCH"))
	
	local matchingemail = ( Email1 ~= "" and Email2 ~= "" and Email1 == Email2 and ValidEmails )
	NEWACCOUNT_FIELDS.EMAIL:ShowMarker(matchingemail)
	NEWACCOUNT_FIELDS.EMAIL2:ShowMarker(matchingemail)
	
	local Pass1 = NEWACCOUNT_FIELDS.PASSWORD:GetText()
	local Pass2 = NEWACCOUNT_FIELDS.PASSWORD2:GetText()
	local ValidPassword = ( Pass1 ~= "" and Pass2 ~= "" and Pass1 == Pass2 )
	NEWACCOUNT_FIELDS.PASSWORD2:ShowErrorRollout(Pass1 ~= "" and Pass2 ~= "" and not ValidPassword, Component.LookupText("LOGIN_PASSDONOTMATCH"))

	NEWACCOUNT_FIELDS.PASSWORD:ShowMarker(ValidPassword)
	NEWACCOUNT_FIELDS.PASSWORD2:ShowMarker(ValidPassword)
end

function AccountCreation_ValidationCheck()
	local Email1 = NEWACCOUNT_FIELDS.EMAIL:GetText()
	local Email2 = NEWACCOUNT_FIELDS.EMAIL2:GetText()
	local Email1_Valid = isValidEmail(Email1)
	local Email2_Valid = isValidEmail(Email2)
	local ValidEmailEntries = ( Email1_Valid and Email2_Valid )
	NEWACCOUNT_FIELDS.EMAIL:ShowErrorRollout(not Email1_Valid, Component.LookupText("LOGIN_INVALIDEMAIL"))
	NEWACCOUNT_FIELDS.EMAIL2:ShowErrorRollout(Email1 ~= "" and Email2 ~= "" and Email1 ~= Email2, Component.LookupText("LOGIN_EMAILSDONOTMATCH"))
	
	local Pass1 = NEWACCOUNT_FIELDS.PASSWORD:GetText()
	local Pass2 = NEWACCOUNT_FIELDS.PASSWORD2:GetText()
	local ValidPassword = ( Pass1 ~= "" and Pass2 ~= "" and Pass1 == Pass2 )
	NEWACCOUNT_FIELDS.PASSWORD:ShowErrorRollout(#Pass1 == 0, "Enter Password")
	NEWACCOUNT_FIELDS.PASSWORD2:ShowErrorRollout(Pass1 ~= "" and Pass2 ~= "" and not ValidPassword, Component.LookupText("LOGIN_PASSDONOTMATCH"))
	
	local Country = COUNTRY_INFO[select(2, NEWACCOUNT_FIELDS.COUNTRY.DROPDOWN:GetSelected())]
	
	local birth_day_val = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.DAY:GetSelected())
	local birth_month_val = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.MONTH:GetSelected())
	local birth_year_val = select(2, NEWACCOUNT_FIELDS.BIRTHDAY.DROPDOWNS.YEAR:GetSelected())
	local ValidBirthdate = false
	local date = System.GetDate("*t");
	
	if ( birth_year_val == 0 or birth_day_val == 0 or birth_month_val == 0 ) then
		ValidBirthdate = false
		ShowErrorRollout( NEWACCOUNT_FIELDS.BIRTHDAY.GROUP, true, Component.LookupText("LOGIN_SET_BIRTHDAY") )
	else
		ValidBirthdate = true
		ShowErrorRollout( NEWACCOUNT_FIELDS.BIRTHDAY.GROUP, false )
	end
	
	if(Country and Country.code) then
		ShowErrorRollout( NEWACCOUNT_FIELDS.COUNTRY.GROUP, false )
	else
		ShowErrorRollout( NEWACCOUNT_FIELDS.COUNTRY.GROUP, true, Component.LookupText("LOGIN_SET_COUNTRY") )
	end
	
	if not(ValidEmailEntries and ValidPassword and ValidBirthdate and Country) then
		return false;
	end
	return true;
end

--------------------------
-- TextInputField (TIF) --
--------------------------

function SetupTextInputField(WIDGET, args)
	--[[ possible args:
		.region		= string; will override the border art's texture region
		.OnSubmit	= this function will be called when the user triggers a Submit
		.OnTextChange = this function will be called when the text field changes
		.masked		= bool; will mask password as asterisks
		.whitespace	= bool; will disallow whitespace inputs if false
	--]]
	local TIF = {
		GROUP = WIDGET,
		PROMPT = WIDGET:GetChild("EmptyPrompt"),
		GHOSTINPUT = WIDGET:GetChild("GhostInput"),
		TEXT_INPUT = WIDGET:GetChild("TextInput"),
		EDGE_GLOW = WIDGET:GetChild("EdgeGlow"),
		ROLLOUT = WIDGET:GetChild("ErrorRollout"),
		ROLLOUTTEXT = WIDGET:GetChild("ErrorRollout.Text"),
		MARKER = WIDGET:GetChild("Marker"),
		hasFocus = false,
		ghosted=false,
	};
	-- set ghost text
	if args.ghost then
		TIF.GHOSTINPUT:SetText(args.ghost)
	end
	
	-- override alignment
	if args.align then
		TIF.PROMPT:SetAlignment("halign", args.align)
		TIF.TEXT_INPUT:SetAlignment("halign", args.align)
	end
	
	-- override region
	if (args.region) then
		TIF.ART:SetRegion(args.region);
	end
	
	-- set prompt text
	TIF.PROMPT:SetText(args.prompt or Component.LookupText(WIDGET:GetTag()));
	
	-- params
	TIF.TEXT_INPUT:SetMasked(args.masked);
	TIF.TEXT_INPUT:SetWhitespace(args.whitespace ~= false);
	
	local function UpdatePromptOpacity()
		local alpha = 0;
		if (TIF.TEXT_INPUT:GetText() == "") then
			if (TIF.hasFocus) then	alpha = .6;
			else					alpha = 1;
			end
		end
		TIF.PROMPT:ParamTo("alpha", alpha, .1, 0, "ease-in");
	end
	
	function TIF:ShowGhost(bool)
		TIF.ghosted = bool
		TIF.GHOSTINPUT:Show(bool)
		TIF.PROMPT:Show(not bool)
	end
	
	-- bind text input events
	TIF.TEXT_INPUT:BindEvent("OnGotFocus", function()
		TIF.hasFocus = true;
		UpdatePromptOpacity();
	end);
	
	TIF.TEXT_INPUT:BindEvent("OnLostFocus", function()
		TIF.hasFocus = false;
		UpdatePromptOpacity();
	end);
	
	TIF.TEXT_INPUT:BindEvent("OnTextChange", function(p)
		System.PlaySound(SOUND_KEYSTROKE);
		if (args.OnTextChange) then
			args.OnTextChange(TIF, p.user);
		end
		if p.user and TIF.ghosted then
			TIF:ShowGhost(false)
		end
		UpdatePromptOpacity();
	end);
	
	if (args.OnSubmit) then
		TIF.TEXT_INPUT:BindEvent("OnSubmit", args.OnSubmit);
	end
	
	function TIF:ShowMarker(show)
		local dur = 0.1
		if show then
			TIF.MARKER:ParamTo("alpha", 0.95, dur)
		else
			TIF.MARKER:ParamTo("alpha", 0, dur)
		end
	end
	
	-- Event Coloration
	function TIF:FlashError()
		-- Flicker
		TIF.EDGE_GLOW:ParamTo("tint", "#FF0000", 0.05)
		TIF.EDGE_GLOW:ParamTo("alpha", 0.7, 0.05)
		TIF.EDGE_GLOW:ParamTo("glow", "#20FF0000", 0.05)
		TIF.EDGE_GLOW:QueueParam("tint", "#27333F", 0.05)
		TIF.EDGE_GLOW:QueueParam("alpha", 0.5, 0.05)
		TIF.EDGE_GLOW:QueueParam("glow", "#00FF0000", 0.05)
		TIF.EDGE_GLOW:QueueParam("tint", "#FF0000", 0.05)
		TIF.EDGE_GLOW:QueueParam("alpha", 0.7, 0.05)
		TIF.EDGE_GLOW:QueueParam("glow", "#20FF0000", 0.05)
		TIF.EDGE_GLOW:QueueParam("tint", "#27333F", 0.05)
		TIF.EDGE_GLOW:QueueParam("alpha", 0.5, 0.05)
		TIF.EDGE_GLOW:QueueParam("glow", "#00FF0000", 0.05)
		
		-- Soft Glow
		TIF.EDGE_GLOW:QueueParam("tint", "#FF0000", 0.25, "ease-out")
		TIF.EDGE_GLOW:QueueParam("alpha", 0.7, 0.25, "ease-out")
		TIF.EDGE_GLOW:QueueParam("glow", "#50FF0000", 0.25, "ease-out")
		
		-- Fade to Normal
		TIF.EDGE_GLOW:QueueParam("tint", "#27333F", 1,  8,  "ease-in")
		TIF.EDGE_GLOW:QueueParam("alpha", 0.7, 1, 8, "ease-in")
		TIF.EDGE_GLOW:QueueParam("glow", "#00FF0000", 1,  8,  "ease-in")
	end
	
	function TIF:ShowErrorRollout(show, text)
		if show then
			-- Soft Glow
			TIF.EDGE_GLOW:ParamTo("tint", "#FF0000", 0.25, "ease-out")
			TIF.EDGE_GLOW:ParamTo("alpha", 0.7, 0.25, "ease-out")
			TIF.EDGE_GLOW:ParamTo("glow", "#50FF0000", 0.25, "ease-out")
		else
			-- Fade to Normal
			TIF.EDGE_GLOW:ParamTo("tint", "#27333F", 0.25, "ease-in")
			TIF.EDGE_GLOW:ParamTo("alpha", 0.7, 0.25, "ease-in")
			TIF.EDGE_GLOW:ParamTo("glow", "#00FF0000", 0.25, "ease-in")
		end
		--[[
		if not show then
			TIF.ROLLOUT:ParamTo("alpha", 0, 0.1, 0.1)
			TIF.ROLLOUT:MoveTo("left:_; width:0", 0.2, "smooth")
			TIF.ROLLOUTTEXT:MoveTo("center-x:50%-20", 0.2, "smooth")
		elseif text and show then
			TIF.ROLLOUTTEXT:SetText(text)
			local Width = TIF.ROLLOUTTEXT:GetTextDims(false).width
			
			TIF.ROLLOUTTEXT:MoveTo("center-x:50%", 0.3, "smooth")
			TIF.ROLLOUT:ParamTo("alpha", 1, 0.2)
			TIF.ROLLOUT:MoveTo("left:_; width:"..Width + 20, 0.2, "smooth")
		end
		--]]
		ShowErrorRollout(TIF.GROUP, show, text)

	end
	
	-- shortcuts
	function TIF:GetText()
		return TIF.TEXT_INPUT:GetText();
	end
	function TIF:SetText(text)
		TIF.TEXT_INPUT:SetText(text);
		UpdatePromptOpacity();
	end
	function TIF:SetFocus()
		return TIF.TEXT_INPUT:SetFocus();
	end
	
	return TIF;
end

function ShowErrorRollout(parent, show, text)
	local Rollout = parent:GetChild("ErrorRollout")
	local RolloutText = parent:GetChild("ErrorRollout.Text")
	if not show then
		Rollout:ParamTo("alpha", 0, 0.1, 0.1)
		Rollout:MoveTo("left:_; width:0", 0.2, "smooth")
		RolloutText:MoveTo("center-x:50%-20", 0.2, "smooth")
	elseif text and show then
		RolloutText:SetText(text)
		local Width = RolloutText:GetTextDims(false).width
		
		RolloutText:MoveTo("center-x:50%", 0.3, "smooth")
		Rollout:ParamTo("alpha", 1, 0.2)
		Rollout:MoveTo("left:_; width:"..Width + 20, 0.2, "smooth")
	end
end


------------------
-- Focus Groups --
------------------
function ToggleFocusGroups(mode)
	local oldmode = g_ActiveMode
	if oldmode == MODE_LOGIN then
		CONFIRM_GROUP:SetFocusable(false)
		ACCOUNTCREATE_GROUP:SetFocusable(false)
		REMEMBER:SetFocusable(false)
		PW_REMEMBER:SetFocusable(false)
	elseif oldmode == MODE_ACCOUNTCREATE then
		SUBMITACCOUNT_GROUP:SetFocusable(false)
	elseif oldmode == MODE_PASSWORDRESET then
		PASSWORDRESET_BUTTON:SetFocusable(false)
	elseif oldmode == MODE_TWOFACTOR then
		w_SubmitTotp:SetFocusable(false)
		w_EmailTotpCode:SetFocusable(false)
		w_TotpSupport:SetFocusable(false)
		w_RememberAuth:SetFocusable(false)
	end
	
	if mode == MODE_LOGIN then
		CONFIRM_GROUP:SetFocusable(true)
		ACCOUNTCREATE_GROUP:SetFocusable(true)
		REMEMBER:SetFocusable(true)
		PW_REMEMBER:SetFocusable(true)
		--callback(function() ACCOUNT_INPUT:SetFocus(); end, nil, 1.0) --has to be drawn to get focus
		SetLoginInputBoxFocus()
	elseif mode == MODE_ACCOUNTCREATE then
		SUBMITACCOUNT_GROUP:SetFocusable(true)
		callback(function() NEWACCOUNT_FIELDS.EMAIL:SetFocus() end, nil, 0.2)
	elseif mode == MODE_PASSWORDRESET then
		PASSWORDRESET_BUTTON:SetFocusable(true)
	elseif oldmode == MODE_TWOFACTOR then
		w_SubmitTotp:SetFocusable(true)
		w_EmailTotpCode:SetFocusable(true)
		w_TotpSupport:SetFocusable(true)
		w_RememberAuth:SetFocusable(true)
		
		w_EmailTotpCode:SetFocus()
	end
end

--------------------
-- Warning Toggle --
--------------------

function ToggleWarningPanel(show, reverse)
	local dur = 0.2
	if not reverse then
		if show then
			WARNING_GROUP:Show(true)
			WARNING_GROUP:ParamTo("alpha", 1, dur)
			WARNING_GROUP:MoveTo("top:28.09%+379; bottom:28.09%+460", dur)
		else
			WARNING_GROUP:Show(false, dur)
			WARNING_GROUP:ParamTo("alpha", 0, dur)
			WARNING_GROUP:MoveTo("top:28.09%+379 bottom:28.09%+389", dur)
		end
	else
		if show then
			WARNING_GROUP:Show(true)
			WARNING_GROUP:ParamTo("alpha", 1, dur * 2.75)
			WARNING_GROUP:MoveTo("top:28.09%+379; bottom:28.09%+460", dur * 2.75)
		else
			WARNING_GROUP:Show(false, dur)
			WARNING_GROUP:ParamTo("alpha", 0, dur)
			WARNING_GROUP:MoveTo("top:28.09%+449; bottom:28.09%+460", dur)
		end
	end
end

----------------- --
-- Warning Notice --
----------------- --
function ShowWarningNotice(params)
	local WIDGET = params.widget or LOGIN_NOTICE
	if params.show then
		local Tint = params.tint or "#FFFFFF"
		local Glow = params.glow or "#000000"
		
		if params.textkey then
			WIDGET:SetTextKey(params.textkey)
		elseif params.text then
			WIDGET:SetText(params.text)
		end
		WIDGET:SetTextColor(Tint)
		WIDGET:SetParam("glow", Glow)
		
		if params.flicker then
			for i=1,2 do
				WIDGET:QueueParam("alpha", 1, 0.05)
				WIDGET:QueueParam("alpha", 0.7, 0.05)
			end
		end

		WIDGET:QueueParam("alpha", 1, 0.25, "ease-out")
		
		if params.fade then
			local dur = params.dur or 12
			-- Fadeout
			WIDGET:QueueParam("alpha", 0, 1, 12, "ease-in")
		end
	else
		WIDGET:ParamTo("alpha", 0, 0.1)
	end
end


----------------------------
-- Password Reset Request --
----------------------------
local g_ResetPending = false
function RequestNewPassword(AccountEmail)
	-- Basic Account Email Validation
	if isValidEmail(AccountEmail) and not g_ResetPending then
		local function OnResponse(resp, err)
			-- Return will be in HTML and cause HTTP.IssueRequest to error, so we look for status within Error.
			if (err) then
				-- Display Error Message
				PASSRESETFAIL_TEXT:SetTextKey("LOGIN_RESET_FAILED", err.status)
				PASSRESETFAIL_TEXT:ParamTo("alpha", 1, 0.5)
			else
				if (resp.success) then
					-- Boot to Login Window
					SwitchLoginMode(MODE_LOGIN)
					-- Return Success and Check Email
					ShowWarningNotice({widget=LOGIN_NOTICE, show=true, textkey="LOGIN_RESET_SUCCESS", tint="#44AAFF", glow="#10000066", fade=true})
				else
					-- other failure; bad e-mail?
					--ShowWarningNotice({widget=LOGIN_NOTICE, show=true, textkey="LOGIN_RESET_INVALID", tint="#FFAA44", glow="#10000066", fade=true})
					PASSRESETFAIL_TEXT:SetTextKey("LOGIN_RESET_INVALID")
					PASSRESETFAIL_TEXT:ParamTo("alpha", 1, 0.5)
				end
			end
			g_ResetPending = false
		end
		HTTP.IssueRequest(System.GetOperatorSetting("web_accounts_host").."/password_reset/create_from_game_client", "post", {email=AccountEmail}, OnResponse)
		g_ResetPending = true
	else
		-- Invalid Account Email Error
		PASSRESETFAIL_TEXT:SetTextKey("LOGIN_RESET_INVALID")
		PASSRESETFAIL_TEXT:ParamTo("alpha", 1, 0.5)
		PASSRESETFAIL_TEXT:QueueParam("alpha", 0, 0.5, 5)
	end
end

function isValidEmail(Email)
	-- From: http://lua-users.org/wiki/StringRecipes (Match Email addresses)
	return ( unicode.find(Email, "[A-Za-z0-9%.%%%+%-]+@[A-Za-z0-9%.%%%+%-]+%.%w%w%w?%w?") )
	--return ( unicode.find(Email, "@.") ~= nil and unicode.find(Email, "%..") ~= nil )
end


----------------------------
-- Tooltips				  --
----------------------------

function HideToolTip()
	Tooltip.Show(nil);
end
