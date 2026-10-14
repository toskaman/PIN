
--
-- ZoneSelection
--   by: John Su
--







require "table";
require "unicode";
require "math";

require "lib/lib_Callback2"
require "lib/lib_RowScroller"
require "lib/lib_TextFormat"
require "lib/lib_RoundedPopupWindow";
require "lib/lib_Spinner"


------------------------- Constants -------------------------
local CONSTANTS = {}--We have a problem where we hit the limit of 60 local variables, so some will be stored in this table

local FRAME_PANEL	= Component.GetFrame("Main");
local FRAME_LOADING	= Component.GetFrame("LoadingFrame");
local FRAME_PVP_WARN = Component.GetFrame("PvpWarning")

--local PAPERDOLL_GROUP = Component.GetWidget("paperdoll")
--local PAPERDOLL = Component.GetWidget("preview")

local PANEL_CHARPREVIEW	= Component.GetWidget("CharPreview");
local PANEL_CHARNEWS	= Component.GetWidget("CharNews");
local PANEL_COMMUNITYNEWS	= Component.GetWidget("CommunityNews");
--local PAPERDOLL = Component.GetWidget("preview")
local CHAR_MODEL = nil
local PREVIEW_ICON = Component.GetWidget("PreviewIcon");
local PREVIEW_NAME = Component.GetWidget("PreviewName");
local PREVIEW_LEVEL = Component.GetWidget("PreviewLevel");
local PREVIEW_BATTLEFRAMENAME = Component.GetWidget("PreviewBattleframeName");
--local PANEL_CHARRESTORE = Component.GetWidget("RestoreChar")--Removed, since the delete button now toggles character deletion
local MOUSEBLOCKER			= Component.GetWidget("MouseBlocker")
local PANEL_PHONEAUTH	= Component.GetWidget("PhoneAuthSetup")



























--local CHAR_NAME		= Component.GetWidget("CharName");

local FOSTER_CONTAINER = Component.GetWidget("CharSelectGroup")--Component.GetWidget("foster_container")
local CHARSELECTARROW_LEFT_ART = Component.GetWidget("CharArrow_Left_Art")
local CHARSELECTARROW_RIGHT_ART = Component.GetWidget("CharArrow_Right_Art")

local RS_NEWS

local ENTERWORLD_BTN	= Component.GetWidget("EnterWorldGroup");
local ENTERWORLD_TEXT	= Component.GetWidget("EnterWorldText")


local WARNING_GROUP		= Component.GetWidget("WarningGroup")
local NOTICE_TEXT		= Component.GetWidget("NoticeText");


local DELETECHAR		= Component.GetWidget("DeleteChar")
local DELETECHAR_ICON	= DELETECHAR:GetChild("TrashIcon")
local DELETECHAR_TEXT	= Component.GetWidget("Delete_Text")


local UNLOCK_POPUP = nil;
local DELETE_POPUP = nil;
--local DELETE_WARN_TEXT			= Component.GetWidget("WarnText");

--local DELETE_INPUT
local DELETE_BTN				= Component.GetWidget("CharacterDeleteGroup")

--local DELETE_INPUT_GROUPS		= Component.GetWidget("DeleteInputGroups")

local NEWCODE_BTN				= Component.GetWidget("EmailNewCode")

local DELETE_CONFIRMATION_WORD = Component.LookupText("LOGIN_DELETE_CONFIRMATION_WORD")

local CAIS_GROUP		= Component.GetWidget("CAISGroup")
local CAIS_TIMER		= Component.GetWidget("CAIS_timer")

local SINZONE = "default"

-- Display Modes
CONSTANTS.MODE_HIDE = 0
CONSTANTS.MODE_CHARLIST = 1
CONSTANTS.MODE_CHARDELETE = 2
CONSTANTS.MODE_PHONEAUTH = 3

--local DECALTYPE_SKIN_TATTOO = 0--UNUSED
CONSTANTS.DECALTYPE_FRAME_DECAL = 1

--local COLOR_ACCORD	= "9ACD32";--UNUSED
--local COLOR_CHOSEN	= "8060A0";--UNUSED
CONSTANTS.COLOR_MALE	= "80A0FF";--Used, but not in an important way
--local COLOR_FEMALE	= "F06080";--UNUSED
CONSTANTS.COLOR_LOST_ZONE = "FF4060";
CONSTANTS.COLOR_GAIN_ZONE = "40FFA0";

CONSTANTS.ZONE_PULSE_PERIOD = 30;	-- auto pulse once every 30 seconds

CONSTANTS.SOUND_BACK		= "Play_UI_Login_Back";
CONSTANTS.SOUND_CLICK		= "Play_UI_Login_Click";
CONSTANTS.SOUND_CONFIRM		= "Play_UI_ZoneSelect_Confirm";
CONSTANTS.SOUND_KEYSTROKE	= "Play_UI_Login_Keystroke";
--local SOUND_ROLLOVER	= "Play_SFX_UI_AbilitySelect01_v4"--UNUSED

-- Zone Marker Highlight levels
--local ZMH_UNFOCUSED	= 0;--UNUSED
--local ZMH_FOCUSED	= 1;--UNUSED
--local ZMH_SELECTED	= 2;--UNUSED

CONSTANTS.COMMON_OWNER		= {"root", "r5_exec"};
CONSTANTS.COMMON_COLOR		= "AAAAAA";
CONSTANTS.UNCOMMON_COLOR	= "AAEEFF";
CONSTANTS.COMMON_OFF_COLOR	= "908080";
CONSTANTS.MISMATCH_COLOR	= "FFAAAA";
--CONSTANTS.VERSUS_COLOR		= "606080";--UNUSED

local PVP_KEY = "350A633"

local AUTOMATCHES = {
	{name="Open World",			pvpType="PVE",			zone_name="Copacabana Beta"},
}

local c_CAISBlinkSpeed = 0.5
local CAIS_ICON_B				= Component.GetWidget("warning_icon_bright")

-- POP URLS
local URL_IPHONE_RED5AUTH 		= "https://itunes.apple.com/us/app/firefall-authenticator/id670481790?mt=8"
local URL_IPHONE_GOOGLEAUTH 	= "https://itunes.apple.com/us/app/google-authenticator/id388497605?mt=8"
local URL_ANDROID_GOOGLEAUTH 	= "https://play.google.com/store/apps/details?id=com.google.android.apps.authenticator2&hl=en"

------------------------- Variables -------------------------
local servList		= {};
local d_charList	= {};
local d_zoneList	= {};

local w_CHARACTERPLATES = {}
local g_SelectedCP
local w_NEWSPLATES = {}
local g_devMode = false;
local g_releaseMode = true;
local g_loggedInWith = nil;
local g_intentToClose = false;
local g_autoCharName	= nil;
local g_autoCharId		= nil;
local g_autoZonePulseKill = 3;	-- stop trying when this hits zero
local cb_ZonePulse		= nil;
local g_ZoneListUrl		= nil;
local g_lastMatrixUrl	= nil;
local g_logZoneRequest	= true;
local g_autoLogin		= false;	-- logs in ASAP
local g_JoinWorldAfterIntro = false
local g_account = "";
local g_character_limit = nil
local g_rb_balance = 0
local g_locked_slot = nil
local g_HTTPRequestQueue = {}
local cb_HTTPRequest = nil
local g_ActiveMode = CONSTANTS.MODE_HIDE
local cb_CAISBlink
local g_Language = ""
local g_is_vip
local g_temporarilydisablerestore = false

local g_characterselectoffsetx = 0

local g_enteringworld
local g_pendingAutoEnter = false









----- Loading spinner object
local c_spinnergroup = Component.GetWidget("spinner")
local c_spinner = Spinner.Create(c_spinnergroup)
c_spinnergroup:GetChild(1):SetDims("dock:fill")

local g_ignorelistcharactersresponse = false--Kind of hacky, but this is so that it ignores OnListCharactersResponse if you back out of the character creation screen and then immediately create a new character again before ListCharactersResponse is received

local c_slotsize_deselected = 78--Space between the beginning of one slot and another when the slot is not selected
local c_slotsize_selected = 120--Slots expand when selected

local c_BOTTOMICONOFFSETY = {--Some battleframe icons seem off-center; this attempts to correct that
	DREADNAUGHT = 5,
	RECLUSE = 1,
	MAMMOTH = 1,
	FIRECAT = 1,
}

--These are to refresh the text objects for the character names in they change width
--The reason is that if the player logs in too fast with Chinese characters, the font takes longer to load, which tricks the UI into thinking the characters aren't there
local g_characternamewidths = {}
local g_performcharacernamewidthcheckloop = true

------------------------- Initialization -------------------------

function OnComponentLoad()
    -- Cache zone selection sinvironment right away
	Sinvironment.CacheZone(SINZONE);

	g_ZoneListUrl = System.GetOperatorSetting("clientapi_host").."/api/v1/server/list"
	g_Language = System.GetLocale()
	if g_Language == "zh" then
		local SPLASH = Component.GetWidget("Splash")
		SPLASH:SetTexture("SplashZh")
	end
	


















	cb_ZonePulse = Callback2.Create()
	cb_ZonePulse:Bind(AutoZonePulse)

	--DELETE_INPUT = SetupTextInputField(Component.GetWidget("CharacterName_Input"), {OnTextChange=DeleteCharacter_TextChange, whitespace=false, art=false});	--No Submit, player must hit Delete button
		
	--ENTERWORLD_BTN:SetFocusable(true)

	DELETE_BTN:Disable()
	DELETE_BTN:Autosize()

	NEWCODE_BTN:BindEvent("OnSubmit", function() EmailTotp(NEWCODE_BTN) end)
	
	local URL1 = Component.GetWidget("AuthPopUrl1");
	URL1:BindEvent("OnSubmit", function() System.PopUrl(URL_IPHONE_RED5AUTH) end)

	local URL2 = Component.GetWidget("AuthPopUrl2");
	URL2:BindEvent("OnSubmit", function() System.PopUrl(URL_IPHONE_GOOGLEAUTH) end)

	local URL3 = Component.GetWidget("AuthPopUrl3");
	URL3:BindEvent("OnSubmit", function() System.PopUrl(URL_ANDROID_GOOGLEAUTH) end)

	if g_Language ~= "zh" then
		PANEL_COMMUNITYNEWS:Show()
		RS_NEWS = RowScroller.Create(Component.GetWidget("NewsListing"))
		RS_NEWS:SetSliderMargin(25, 0)
		RS_NEWS:SetSpacing(0)
		RS_NEWS:UpdateSize()
	else
		PANEL_COMMUNITYNEWS:Hide()
	end


	DELETE_POPUP = RoundedPopupWindow.Create(FRAME_PANEL, nil, "panel");
	DELETE_POPUP:SetDims("center-x:50%; center-y:50%; width:500; height:100")
	local body = Component.CreateWidget([[
		<ListLayout name="body" dimensions="center-y:50%; width:100%; height:0" style="vpadding:16; ignore_other_dim:true" >
			<Text name="text" dimensions="center-x:50%; top:20; width:320; height:16" style="font:Demi_13; halign:center; wrap:true"/>
			<ListLayout name="buttons" dimensions="center-x:50%; top:0; width:224; height:38" style="horizontal:true; hpadding:8; ignore_other_dim:true" >
				<Button name="close" dimensions="width:100; height:30;" style="font:Demi_11;" key="CANCEL">
					<Events>
						<OnSubmit bind="OnCancelDelete"/>
					</Events>
				</Button>
				<Button name="accept" dimensions="width:100; height:30;" class="ButtonDanger" style="font:Demi_11;" key="ACCEPT">
					<Events>
						<OnSubmit bind="OnConfirmDelete"/>
					</Events>
				</Button>
			</ListLayout>
		</ListLayout>
	]], DELETE_POPUP:GetBody());
	
	local text = body:GetChild("text");
	local bounds = text:GetTextDims();
	text:SetDims("height:"..bounds.height);
	
	DELETE_POPUP:SetTitle(Component.LookupText("WARNING"), "#FFFF00", "center")
	DELETE_POPUP:EnableClose(true, OnCancelDelete);
	DELETE_POPUP:Close();
	DELETE_POPUP:TintBack("#FFFFFF");
	
	local bounds = body:GetContentBounds();
	body:SetDims("height:"..bounds.height);
	
	DELETE_POPUP:SetDims("height:"..bounds.height+52);

	UNLOCK_POPUP = RoundedPopupWindow.Create(FRAME_PANEL, nil, "panel");
	UNLOCK_POPUP:SetDims("center-x:50%; center-y:50%; width:500; height:100")
	local body = Component.CreateWidget([[
		<ListLayout name="body" dimensions="center-y:50%; width:100%; height:0" style="vpadding:6; ignore_other_dim:true" >
			<Text name="text" key="CONFIRM_UNLOCK_CHAR" dimensions="center-x:50%; top:20; width:100%-20; height:16" style="font:Demi_13; halign:center; wrap:true"/>
			<Group name="buttons" dimensions="center-x:50%-4; top:0; width:332; height:38" >
				<Button name="accept" dimensions="right:50%; width:150; height:30; center-y:50%;" class="ButtonStore" style="font:UbuntuMedium_11; icon:currency_new; icon-region:redbean_16;">
					<Events>
						<OnSubmit bind="OnConfirmUnlock"/>
					</Events>
				</Button>
				<StillArt name="icon" dimensions="height:16; width:16; center-y:50%; left:60%+4" style="texture:currency_new; region:redbean_16"/>
				<Text name="Text" dimensions="left:60%+20; width:150; height:22; center-y:50%;" style="font:UbuntuMedium_11; valign:center; halign:left"/>
			</Group>
			<Text name="InsufficientFunds" key="ERR_INSUFFICIENT_FUNDS" dimensions="center-x:50%; bottom:100%-40; height:16; width:100%" style="font:Narrow_13; halign:center; valign:bottom; wrap:true; color:FF8080; alpha:0"/>
			<Button name="close" dimensions="width:100; height:30;" style="font:Demi_11;" key="CANCEL">
				<Events>
					<OnSubmit bind="OnCancelUnlock"/>
				</Events>
			</Button>
		</ListLayout>
	]], UNLOCK_POPUP:GetBody());
	
	local text = body:GetChild("text");
	local bounds = text:GetTextDims();
	text:SetDims("height:"..bounds.height);
	
	UNLOCK_POPUP:SetTitle(Component.LookupText("WALLET_CONFIRMATION_TITLE"), "#FFFF00", "center")
	UNLOCK_POPUP:EnableClose(true, OnCancelDelete);
	UNLOCK_POPUP:Close();
	UNLOCK_POPUP:TintBack("#FFFFFF");
	
	local bounds = body:GetContentBounds();
	body:SetDims("height:"..bounds.height);
	
	UNLOCK_POPUP:SetDims("height:"..bounds.height+52);

	--switch phone auth depending on region
	if System.GetLocale() == "zh" then
		local NORMAL_AUTH = PANEL_PHONEAUTH:GetChild("NormalPhoneAuth")
		local CHINA_AUTH = PANEL_PHONEAUTH:GetChild("ChinesePhoneAuth")
		NORMAL_AUTH:Show(false)
		
		--NOTE(Mike): Temporarily disable QR auth in china
		CHINA_AUTH:Show(false)
		Component.GetWidget("AuthButton"):Show(false)
	end


	Masana_Initialize()
end

function Masana_Initialize()
	local outer = Component.GetWidget("FancyCircle_Outer")
	local inner = Component.GetWidget("FancyCircle_Inner")
	CHARSELECTARROW_RIGHT_ART:SetParam("rotation",3.14)

	if not Component.CreateRenderTarget("OuterCircleRT", 1024, 1024, 1) then
		error("Could not create render target for entity plate")
	end
	Component.SetRenderTargetRegion("OuterCircleRT", 1, "all", 0, 0, 1024, 1024) --top, left, right, bottom

	local outerframe = Component.GetFrame("TexFrame")--Component.CreateFrame("TextureFrame")
	outerframe:SetTexture("OuterCircleRT", "all")

	--outer:SetMaskTexture("circlemask_outer")
	--inner:SetMaskTexture("circlemask_inner")
	Component.GetWidget("FinalCircle"):SetTexture("OuterCircleRT")
	Component.GetWidget("FinalCircle"):SetMaskTexture("circlemask")

	AnimateRings()
end

function OnOperatorReady()
	g_ZoneListUrl = System.GetOperatorSetting("clientapi_host").."/api/v1/server/list"
end

------------------------- Animations -------------------------

--Mini pseudo-RNG
local randomnum_s = 1337--seed
local function randomnum()
	randomnum_s = (randomnum_s*7+34059)%9001
	return randomnum_s/9001
end

local Animate_Outer,Animate_Inner
local outerrotation,innerrotation = 3,0
local c_tickspacing = .1
function AnimateOuter_PlayTickSounds(duration)--A bit annoying after a while; disabled for now
	duration = duration-c_tickspacing
	if duration <= 0 then
		System.PlaySound("PLAY_UI_BEEP_SHORT_03")
		return
	elseif duration > c_tickspacing then
		System.PlaySound("PLAY_UI_BEEP_SHORT_04")
	end
	callback(function() AnimateOuter_PlayTickSounds(duration) end,nil,c_tickspacing)
end
function AnimateRings()
	local duration = randomnum()*.5+.7
	local wait = randomnum()*.5+.7
	local outerrotationchangedir = outerrotation < .5 and 1 or outerrotation > 5.78 and -1 or randomnum() < .5 and -1 or 1
	outerrotation = outerrotation+(.3+randomnum()*.2)*outerrotationchangedir
	local expandtime = .1
	local contracttime = .2
	local totaltime = duration+wait+expandtime+contracttime

	local outer = Component.GetWidget("FancyCircle_Outer")
	outer:MoveTo("width:98%;height:98%;center-x:50%;center-y:50%;",expandtime)

	local inner = Component.GetWidget("FancyCircle_Inner")
	innerrotation = innerrotation+totaltime*.1

	inner:ParamTo("rotation",innerrotation,totaltime)

	callback(function()
		outer:ParamTo("rotation",outerrotation,duration)
		--AnimateOuter_PlayTickSounds(duration)--UNCOMMENT FOR FANCY SOUNDS
	end,nil,expandtime)
	callback(function()
		outer:MoveTo("width:95%;height:95%;center-x:50%;center-y:50%;",contracttime)
	end,nil,expandtime+duration)

	callback(AnimateRings,nil,totaltime)
end

local disableanimatebottomcharacterinfo
local lastanimatebottomcharacterinfotext
local animatebottomcharacterinfoid = 0
function AnimateBottomCharacterPanelEntrance()
	local resinfo = System.GetResInfo()
	local charpreviewheight = resinfo.windowHeight*.2
	local charpreviewwidth = charpreviewheight*2.65384615385

	local PANELENTRANCEDUR = .5

	--Move the panel in
	PANEL_CHARPREVIEW:SetDims("center-x:50%; height:"..tostring(charpreviewheight).."; width:"..tostring(charpreviewwidth).."; top:100%")
	PANEL_CHARPREVIEW:MoveTo("center-x:50%; height:"..tostring(charpreviewheight).."; width:"..tostring(charpreviewwidth).."; bottom:102.5%",PANELENTRANCEDUR,"ease-in")

	disableanimatebottomcharacterinfo = true
	callback(function()
		disableanimatebottomcharacterinfo = false
		AnimateBottomCharacterInfo()
	end,nil,PANELENTRANCEDUR)
end
function ResetBottomCharacterInfo()
	PREVIEW_NAME:SetDims("center-y:66%; height:100; right:58%-3; width:0;")
	PREVIEW_BATTLEFRAMENAME:SetDims("bottom:66%-2; height:100; left:58%+3; width:0;")
	PREVIEW_LEVEL:SetDims("top:66%+2; height:100; left:58%+3; width:0;")
end
local preview_name_textwidth = 0
local preview_bframe_textwidth = 0
local c_bottominfodims_name = "center-y:66%; height:100; right:58%-3; width:"
local c_bottominfodims_bfname = "bottom:66%-2; height:100; left:58%+3; width:"
local c_bottominfodims_level = "top:66%+2; height:100; left:58%+3; width:"
function TryForceBottomCharacterInfo()--Used by CharNameWidthCheckLoop to update the bottom character info if the font loads new characters; see the constants section at the top for more info
	--TEMPORARILY REMOVED because there's not really any good way to do this right now
	--[[local curnamedims = PREVIEW_NAME:GetDims()
	PREVIEW_NAME:SetDims(c_bottominfodims_name.."9999;")
	local finalsize = PREVIEW_NAME:GetTextDims().width
	PREVIEW_NAME:SetDims(curnamedims)
	if finalsize ~= preview_name_textwidth then
		PREVIEW_NAME:MoveTo(c_bottominfodims_name..tostring(finalsize),.3)
		preview_name_textwidth = finalsize;
	end

	local curbfnamedims = PREVIEW_BATTLEFRAMENAME:GetDims()
	PREVIEW_BATTLEFRAMENAME:SetDims(c_bottominfodims_bfname.."9999;")
	local finalsize_battleframename = PREVIEW_BATTLEFRAMENAME:GetTextDims().width
	PREVIEW_BATTLEFRAMENAME:SetDims(curbfnamedims)
	if finalsize_battleframename ~= preview_bframe_textwidth then
		preview_bframe_textwidth = finalsize_battleframename
		PREVIEW_BATTLEFRAMENAME:MoveTo(c_bottominfodims_bfname..tostring(finalsize_battleframename),finalsize_battleframename*.0012)
	end--]]
end
function AnimateBottomCharacterInfo()
	if disableanimatebottomcharacterinfo or PREVIEW_NAME:GetText() == lastanimatebottomcharacterinfotext then return end

	animatebottomcharacterinfoid = animatebottomcharacterinfoid+1
	local currentanimatebottomcharacterinfoid = animatebottomcharacterinfoid

	lastanimatebottomcharacterinfotext = PREVIEW_NAME:GetText()

	PREVIEW_NAME:SetDims(c_bottominfodims_name.."9999;")
	local finalsize = PREVIEW_NAME:GetTextDims().width
	preview_name_textwidth = finalsize

	PREVIEW_BATTLEFRAMENAME:SetDims(c_bottominfodims_bfname.."9999;")
	local finalsize_battleframename = PREVIEW_BATTLEFRAMENAME:GetTextDims().width
	preview_bframe_textwidth = finalsize_battleframename

	PREVIEW_LEVEL:SetDims(c_bottominfodims_level.."9999;")
	finalsize_level = PREVIEW_LEVEL:GetTextDims().width
	local leveltexlen = PREVIEW_LEVEL:GetText():len()

	ResetBottomCharacterInfo()

	PREVIEW_NAME:MoveTo(c_bottominfodims_name..tostring(finalsize),.3)

	callback(function()
		if currentanimatebottomcharacterinfoid ~= animatebottomcharacterinfoid then return end
		PREVIEW_BATTLEFRAMENAME:MoveTo(c_bottominfodims_bfname..tostring(finalsize_battleframename),finalsize_battleframename*.0012)
		callback(function()
			if currentanimatebottomcharacterinfoid ~= animatebottomcharacterinfoid then return end
			PREVIEW_LEVEL:MoveTo(c_bottominfodims_level..tostring(finalsize_level),finalsize_level*(leveltexlen == 1 and .003 or .0012))
		end,nil,finalsize_battleframename*.0012)
	end,nil,.25)
end

------------------------- -------------------------

function OnResolutionChanged()

--	PAPERDOLL_GROUP:SetDims("aspect:_; height:50%; center-x:50%; center-y:50%")
--	local bounds = PAPERDOLL_GROUP:GetBounds()
--	log("bounds: " .. tostring(bounds))
end




























function OnPvPWarnEscape()
	--do nothing, we want them to click ok
end

function OnConnect(arg)
	g_devMode = arg.devMode;
	g_releaseMode = arg.releaseMode;
	g_loggedInWith = nil;
	g_account = arg.account;
	g_character_limit = arg.character_limit;
	g_is_vip = arg.is_vip









	if g_is_vip then
		Component.GetWidget("VipGroup"):Show()
	end
	--warn("VIP: "..tostring(g_is_vip))
	
	-- check for automatic re-login
	local oldCreds = System.GetCredentialsInfo();
	local autoRelogin = false;
	if oldCreds ~= nil and oldCreds.characterID ~= nil then
		g_autoCharId = oldCreds.characterID;
		autoRelogin = true;
	end
	
	if (g_releaseMode or autoRelogin) then
		g_automatch = AUTOMATCHES[1];


--		if (autoRelogin) then
--			g_autoLogin = true;
--		end

	else
		g_automatch = nil;
	end
	

	--CONNECT_BT:SetParam("alpha", 0.2);
	g_logZoneRequest = true;

	local url = System.GetOperatorSetting("frontend_host");
	if(arg.create_char) then
		Component.PostMessage("AccountLogin:AccountLogin", "authsuccess");
		CreateCharacter( );
	elseif( url == "" ) then
		Component.PostMessage("AccountLogin:AccountLogin", "login_operator", "cannot request auth address");
	end
	
	local pvpSaved = Component.GetSetting("PvP_Accept_"..tostring(g_account))
	local pvp_seen = g_Language ~= "zh" or pvpSaved == PVP_KEY
	if pvp_seen then
		CheckEULA()
	else
		FRAME_PVP_WARN:Show(true)
	end
	
	Component.PostMessage("AccountLogin:AccountLogin", "authsuccess");
	











	--CAIS warning
	if arg.cais_state == "UNHEALTHY" and arg.cais_expiration ~= nil then
		CAIS_GROUP:Show(true)
		local curTime = System.GetLocalUnixTime()
		local cais_reset_time = arg.cais_expiration - curTime
		CAIS_TIMER:StopTimer()
		CAIS_TIMER:StartTimer(cais_reset_time, true)

		--start blinking the warning icon
		cb_CAISBlink = Callback2.CreateCycle(BlinkWarning)
		cb_CAISBlink:Run(c_CAISBlinkSpeed)
	end
end

function OnCAISChange(args)
	if args.state == "DISABLED" or args.state == "HEALTHY" then
		EndWarningBlink()
		CAIS_GROUP:Show(false)
	end
end

function BlinkWarning()
	if CAIS_ICON_B:GetParam("alpha") < 0.5 then
		CAIS_ICON_B:SetParam("alpha", 0)
		CAIS_ICON_B:ParamTo("alpha", 1, c_CAISBlinkSpeed)
	else
		CAIS_ICON_B:SetParam("alpha", 1)
		CAIS_ICON_B:ParamTo("alpha", 0, c_CAISBlinkSpeed)
	end
end

function EndWarningBlink()
	CAIS_ICON_B:SetParam("alpha", 0)
	if cb_CAISBlink ~= nil then 
		cb_CAISBlink:Stop()
		cb_CAISBlink:Release()
		cb_CAISBlink = nil
	end
end

function OnPvPWarnAccept()
	FRAME_PVP_WARN:Show(false)
	Component.SaveSetting("PvP_Accept_"..tostring(g_account), PVP_KEY)
	CheckEULA()
end

function CheckEULA()
	-- Check if the EULA has been accepted
	local demoMode = tonumber(System.GetConfig("Demo", "DemoMode"));
	local lastAccept = Component.GetSetting("legal", "lastaccepted")
	
	local legal_accepted = lastAccept == "13352B8"
	
	if( legal_accepted ) then
		Component.GenerateEvent("ZONESEL_EVENT_HANDLER", {type="char_request"} );
	else
		Component.PostMessage("Legal:Main", "default", "open");
	end
end

function Button_Auth()
	System.PlaySound("Play_UI_Beep_Short_01")
	Component.PostMessage("ZoneSelection:Main", "mode", "phoneauth")
end

function OnRefreshCharactersRequest()
	System.RefreshCharactersList();

	if g_Language ~= "zh" then
		GetNews()
	end
end

------------------------- Character Selection and Play Button -------------------------
local charselectionbuttonloop_speed = 0--Current scrolling speed (accelerates the longer an arrow button is held down)
local charselectionbuttonloop_going--To make sure it's not possible to have multiple loops going at the same time (or else I think it might be possible to make the characters scroll extra-quickly if the game is lagging and you click twice)
local charselectmoveddistance = 0--To make the tick sound work when scrolling through the characters

--This loop is run if you click on one of the character selection arrow buttons; it lasts until the button is released
function CharSelectionButtonLoop(direction)
	if direction < 0 then
		local screenwidth = System.GetResInfo().windowWidth
		if g_characterselectoffsetx < screenwidth-325-c_slotsize_deselected*#w_CHARACTERPLATES then
			g_characterselectoffsetx = screenwidth-320-c_slotsize_deselected*#w_CHARACTERPLATES
			charselectionbuttonloop_going = false
			RepositionCharacterBar()
		end
	else
		if g_characterselectoffsetx > 255+c_slotsize_selected then
			g_characterselectoffsetx = 250+c_slotsize_selected
			charselectionbuttonloop_going = false
			RepositionCharacterBar()
		end
	end
	if not charselectionbuttonloop_going then
		charselectionbuttonloop_speed = 0
		return
	end
	charselectionbuttonloop_speed = charselectionbuttonloop_speed+direction
	g_characterselectoffsetx = g_characterselectoffsetx+charselectionbuttonloop_speed

	charselectmoveddistance = charselectmoveddistance+(charselectionbuttonloop_speed < 0 and -charselectionbuttonloop_speed or charselectionbuttonloop_speed)
	if charselectmoveddistance > c_slotsize_deselected then
		charselectmoveddistance = charselectmoveddistance-c_slotsize_deselected
		System.PlaySound("Play_UI_Login_Click")
	end

	RepositionCharacterBar()
	if not Component.GetMouseButtonState() then
		charselectionbuttonloop_speed = 0
		charselectionbuttonloop_going = false
		return
	end
	callback(function()
		CharSelectionButtonLoop(direction)
	end,nil,.016)
end

--Events for the character selection arrow buttons
function CharSelectionButtonLeft_MouseDown()
	if charselectionbuttonloop_going then return end
	charselectionbuttonloop_going = true
	CharSelectionButtonLoop(1)
end
function CharSelectionButtonRight_MouseDown()
	if charselectionbuttonloop_going then return end
	charselectionbuttonloop_going = true
	CharSelectionButtonLoop(-1)
end
function CharSelectionButtonLeft_MouseEnter()
	CHARSELECTARROW_LEFT_ART:SetParam("exposure",1)
end
function CharSelectionButtonRight_MouseEnter()
	CHARSELECTARROW_RIGHT_ART:SetParam("exposure",1)
end
function CharSelectionButtonLeft_MouseLeave()
	CHARSELECTARROW_LEFT_ART:ParamTo("exposure",0,.15)
	charselectionbuttonloop_going = false
end
function CharSelectionButtonRight_MouseLeave()
	CHARSELECTARROW_RIGHT_ART:ParamTo("exposure",0,.15)
	charselectionbuttonloop_going = false
end

--Repositioning methods
function RepositionCharacterBar()
	if #w_CHARACTERPLATES <= 10 then
		FOSTER_CONTAINER:SetDims("center-x:50%"..tostring((-c_slotsize_deselected*(#w_CHARACTERPLATES-1)-(c_slotsize_selected))/2))
	else
		FOSTER_CONTAINER:SetDims("left:"..tostring(g_characterselectoffsetx))
	end
end

function RepositionCharacterSlots()
	local position = -c_slotsize_deselected-c_slotsize_selected
	Component.GetWidget("MoreSlotsGroup"):SetDims("width:38; height:38; left:"..tostring(position).."; center-y:25;")
	position = position+c_slotsize_selected
	for i,v in pairs(w_CHARACTERPLATES) do
		position = position+(v.selected and c_slotsize_selected or c_slotsize_deselected)
		if v.selected then
			UpdateDeleteChar()
			Component.FosterWidget(DELETECHAR,v.GROUP)
		end
		v.GROUP:MoveTo((v.selected and "width:154; height:74; " or "width:96; height:50; ").."top:_; center-x:"..tostring(v.selected and position-28 or position),.25)
	end
	RepositionCharacterBar()
end

local deletecharbuttonstate_trash
function UpdateDeleteChar(instant)
	if not g_SelectedCP or deletecharbuttonstate_trash == (g_SelectedCP.CHAR.deleted_at == nil) then return end
	local delay = instant and 0 or .25
	deletecharbuttonstate_trash = not deletecharbuttonstate_trash

	if deletecharbuttonstate_trash then
		DELETECHAR:MoveTo("right:100%-4; top:0; height:20; width:36",delay)
		DELETECHAR_ICON:ParamTo("alpha",1,delay)
		DELETECHAR_TEXT:ParamTo("alpha",0,delay)
	else
		local siz = DELETECHAR_TEXT:GetTextDims().width+30
		DELETECHAR:MoveTo("right:100%-4; top:0; height:20; width:"..tostring(siz),delay)
		DELETECHAR_TEXT:ParamTo("alpha",1,delay)
		DELETECHAR_ICON:ParamTo("alpha",0,delay)
	end
end

function UpdateCharPlateName(CP)
	if not CP or not CP.CHAR then return end
	local tempName = CP.CHAR.name
	
	--[[Makes the character name too long for devs
	if ( CP.CHAR.is_dev and  (not unicode.find(CP.CHAR.name,"[R5]",1,true)) ) then
		tempName = "[R5] " .. CP.CHAR.name
	end--]]

	CP.BIGNAME:SetText(tempName)
	tempName = unicode.gsub(tempName,"[R5] ","")

	CP.NAME:SetText(tempName)

	local textdim = CP.NAME:GetTextDims().width
	local dotdotdot = CP.GROUP:GetChild("dotdotdot")

	g_characternamewidths[CP.Index] = textdim

	if textdim < 62 then
		dotdotdot:Hide()
	else
		for i = tempName:len(),1,-1 do
			CP.NAME:SetText(unicode.sub(tempName,1,i))
			textdim = CP.NAME:GetTextDims().width
			if textdim < 62 then
				break;
			end
			textdim = nil
		end
		dotdotdot:SetDims("width:_; height:_; top:_; left: "..tostring(textdim+7))
		dotdotdot:Show()
	end
end

local g_charnamewidthcheckloop_index = 0
local g_charnamewidthcheckloop_going = false
local g_bottomcharacterinfonamewidth = 0
function CharacterNameWidthCheckLoop()--For an explanation, see the comments by g_characternamewidths near the top
	if not g_performcharacernamewidthcheckloop or not w_CHARACTERPLATES or g_charnamewidthcheckloop_going then return end
	g_charnamewidthcheckloop_going = true
	callback(function()
		g_charnamewidthcheckloop_going = false
		CharacterNameWidthCheckLoop()
	end,nil,.2)

	g_charnamewidthcheckloop_index = g_charnamewidthcheckloop_index+1
	if g_charnamewidthcheckloop_index > #w_CHARACTERPLATES then
		g_charnamewidthcheckloop_index = 0
	end

	local CP = w_CHARACTERPLATES[g_charnamewidthcheckloop_index]
	if not CP then return end
	if CP.NAME and CP.NAME:GetTextDims().width ~= g_characternamewidths[g_charnamewidthcheckloop_index] then
		UpdateCharPlateName(CP)
	end

	if CP.selected then
		TryForceBottomCharacterInfo()
	end
end

function OnListCharactersResponse(args)
	
	g_temporarilydisablerestore = false
	if g_ignorelistcharactersresponse then return end
	disableanimatebottomcharacterinfo = true
	lastanimatebottomcharacterinfotext = ""
	ResetBottomCharacterInfo()
	AnimateBottomCharacterPanelEntrance()

	if (args.resp) then
		d_charList = {};
		ClearAll_CharacterPlates()
		local CP_TO_SELECT = nil

		local num_chars = #args.resp.characters
		local max_slots = g_character_limit or 10

		local charactertoselect = System.GetLastCharacter()
		-- PIN (2026-10-06): --character=<name|guid> forces the plate to select (multi-client QA: the
		-- remembered last character is shared by every client of one install).
		local forcedcharacter = System.GetArg("character")
		if forcedcharacter == "" then forcedcharacter = nil end
		local forcedfound = false

		-- PIN RECONSTRUCTION FIX (2026-09-16):
		-- Previously, open_slots was set to g_character_limit (40) and iterated in reverse order
		-- (i = open_slots - o + 1), which generated 38 empty plates at the front,
		-- pushing the player's characters thousands of pixels off-screen to the right.
		-- Now, display all existing characters first, followed by at most ONE empty "CREATE" slot
		-- if the character limit hasn't been reached.
		for i = 1, num_chars do
			local CHAR = args.resp.characters[i];
			local CP = CharacterPlate_Create()

			CHAR._idx = #d_charList+1;
			CHAR.sex = CHAR.current_gender
			CHAR.guid = CHAR.character_guid

			CHAR.color = "#FFFFFF";

			if ( CHAR.sex == nil )then
				CHAR.sex  = "female";
			end
			CHAR.race  = "human";
			CHAR.color = CONSTANTS.COLOR_MALE;

			d_charList[CHAR._idx] = CHAR;

			local tempName = CHAR.name
			
			if ( CHAR.is_dev and  (not unicode.find(CHAR.name,"[R5]",1,true)) ) then
				tempName = "[R5] " .. CHAR.name
			end

			CP:SetCharacter(CHAR, false)

			if forcedcharacter and (CHAR.name == forcedcharacter or tostring(CHAR.guid) == forcedcharacter) then
				CP_TO_SELECT = CP
				forcedfound = true
			elseif not forcedfound and (CP_TO_SELECT == nil or charactertoselect == CP.CHAR.guid) then
				CP_TO_SELECT = CP
			end

			if (g_autoCharId and isequal(g_autoCharId, CHAR.guid)) then
				g_autoCharId = nil
				g_autoCharName = CHAR.name
			end

			if not forcedcharacter and not CHAR.deleted_at and g_autoCharName and g_autoCharName == CHAR.name then
				CP_TO_SELECT = CP
				g_autoCharId = nil
				g_autoCharName = nil
				-- PIN RECONSTRUCTION FIX (2026-09-19): Do NOT auto-enter world
				-- here. System.GetCredentialsInfo() remembers the last-played
				-- character across every relaunch/reconnect, and this used to
				-- immediately call EnterWorld() the moment that character's
				-- plate was found - so the character selection screen never
				-- had a chance to show, even right after a disconnect. We
				-- still honor the remembered character by pre-selecting its
				-- plate (CP_TO_SELECT above), but the player must now
				-- explicitly click Enter World.
				-- g_pendingAutoEnter = true
			end

			CharacterPlate_Refresh(CP)
		end

		if num_chars < max_slots or num_chars == 0 then
			local CREATE_CP = CharacterPlate_Create()
			CREATE_CP:SetCharacter(nil, false)
		end

		open_slots = #w_CHARACTERPLATES
		Component.GetWidget("TopArrowStuff"):Show(open_slots > 10)
		g_characterselectoffsetx = open_slots > 10 and 250 or 0

		if (#d_charList > 0) then
			RequestZoneList();
			ToggleShowMode(CONSTANTS.MODE_CHARLIST);
			if CP_TO_SELECT then
				CharacterPlate_Select(CP_TO_SELECT, true)
			end
			if( not g_devMode ) then
				Component.PostMessage("LoginBackground:Main", "button_mode", "zone_select_del")
			else
				Component.PostMessage("LoginBackground:Main", "button_mode", "zone_select_dev")
			end
			-- Auto-enter world only if auto-login or auto-character is explicitly requested:
			if g_autoLogin then
				g_pendingAutoEnter = true
			end
		else
			g_SelectedCP = nil
			--if( not g_devMode ) then
			--	Component.PostMessage("LoginBackground:Main", "button_mode", "zone_select_new")
			--end
			CreateCharacter();
		end

		Component.PostMessage("AccountLogin:AccountLogin", "authsuccess");

		g_rb_balance = args.resp.rb_balance
		--request locked slots
		if g_SelectedCP then
			CharacterPlateCheck_OnMouseDown(g_SelectedCP)
			local url = System.GetOperatorSetting("clientapi_host").."/api/v2/accounts/character_slots"
			if not HTTP.IsRequestPending(url) then
				HTTP.IssueRequest(url, "GET", nil, OnListLockedCharsResponse)
			end
		end

		RepositionCharacterSlots()
		CharacterNameWidthCheckLoop()
	else
		ShowWaitingScreen(false)
		log("List Characters failed!");
		callback(function()
			ExitToAccount()
			Component.PostMessage("AccountLogin:AccountLogin", "authfail", tostring(err));
		end, nil, 0.2)
	end
end


function OnListLockedCharsResponse(args)
	ShowWaitingScreen(false)
	local UNLOCK_SLOT_GRP = Component.GetWidget("MoreSlotsGroup")
	local hasLockedSlots = args and #args > 0 and args[1] and args[1].rb_cost ~= nil
	UNLOCK_SLOT_GRP:Show(hasLockedSlots)
	g_locked_slot = hasLockedSlots and args[1] or nil
end

function PlayButton_MouseEnter(args)
	ENTERWORLD_BTN:ParamTo("exposure",1,.15)
end
function PlayButton_MouseLeave()
	ENTERWORLD_BTN:ParamTo("exposure",0,.15)
end

function CharacterPlate_Create()
	local GROUP = Component.CreateWidget("CharacterPlate", FOSTER_CONTAINER):GetChild("realgroup")
	local index = #w_CHARACTERPLATES+1
	local CP = {
		-- Widgets
		GROUP = GROUP,
		FOCUSBOX = GROUP:GetChild("FocusBox"),
		INDEX = index,

		ICON = GROUP:GetChild("icon"),
		NAME = GROUP:GetChild("text"),
		BIGNAME = GROUP:GetChild("fulltext"),
		--PICTURE = GROUP:GetChild("portrait"),--At some point we wanted a character portrait here, but couldn't do it because of technical issues with actually getting a character portrait
		BACKGROUND = GROUP:GetChild("bg"),
		DELETED = GROUP:GetChild("deleted"),
		DELETE_DAYS = GROUP:GetChild("delete_days"),
		DELETE_TIME = GROUP:GetChild("delete_time"),
		
		selected = false,
		locked = false,
		CHAR = nil,

		Index = index,

		-- Functions
		SetCharacter = CharacterPlate_SetCharacter,
		Refresh = CharacterPlate_Refresh,
		Select = CharacterPlate_Select,
		Destroy = CharacterPlate_Destroy,
	
	}

	CP.BIGNAME:Hide()
	
	CP.FOCUSBOX:BindEvent("OnMouseDown", function()
		CharacterPlateCheck_OnMouseDown(CP)
		System.PlaySound("PLAY_UI_BEEP_SHORT_01")
	end)
	CP.FOCUSBOX:BindEvent("OnMouseEnter", function()
		if not CP.selected then
			CP.BACKGROUND:ParamTo("exposure",1,.15)
		end
	end)
	CP.FOCUSBOX:BindEvent("OnMouseLeave", function()
		CP.BACKGROUND:ParamTo("exposure",0,.15)
	end)

	--CP.GROUP:SetParam("rotation",60)
	
	w_CHARACTERPLATES[index] = CP

	return CP
end

function CharacterPlate_Destroy(CP)
	if CP.ROW then
		CP.ROW:Remove()
	end
	Component.RemoveWidget(CP.GROUP)
	
	CP = nil
end

function CharacterPlate_SetCharacter(CP, character, locked)

	CP.CHAR = character
	CP.locked = locked
	
	CP:Refresh()
end

local cb_updatecharacterdeletiontime
function UpdateCharacterDeletionTime(CP)
	if cb_updatecharacterdeletiontime then cancel_callback(cb_updatecharacterdeletiontime) cb_updatecharacterdeletiontime = nil end
	if not CP.CHAR then return end
	if CP.CHAR.deleted_at then
		if CP.selected then
			CP.DELETED:ParamTo("alpha", 1,.25)
			local time = CP.CHAR.expires_in
			if CP.FirstCharacterDeletionTimeUpdate then
				time = time-System.GetElapsedUnixTime(CP.FirstCharacterDeletionTimeUpdate)
			else
				CP.FirstCharacterDeletionTimeUpdate = System.GetLocalUnixTime()
			end

			if time < 24*60*60 then
				CP.DELETE_TIME:ParamTo("alpha", 1,.25)
				CP.DELETE_DAYS:ParamTo("alpha",0,.25)

				if time then
					CP.DELETE_TIME:StopTimer()
					CP.DELETE_TIME:StartTimer(time-60, true)--Make the player think the character is going to deleted one minute sooner, just in case someone feels like waiting until the last second to cancel, and they do it and rage when their character is actually deleted because of server response time
				end
			else
				local ONEDAY = 24*60*60
				CP.DELETE_DAYS:ParamTo("alpha", 1,.25)
				CP.DELETE_TIME:ParamTo("alpha",0,.25)
				time = math.floor(time/3600+.5)*3600--Round to the hour
				CP.DELETE_DAYS:SetText(Component.LookupText("TIME_IN_DAYS_AND_HOURS",math.floor(time/ONEDAY),math.floor(time%ONEDAY/60/60+.9999)))
				cb_updatecharacterdeletiontime = callback(UpdateCharacterDeletionTime,CP,60)
			end
		else
			CP.DELETED:ParamTo("alpha", 0,.25)
			CP.DELETE_TIME:ParamTo("alpha", 0,.25)
		end
	end
end

function CharacterPlate_Refresh(CP)
	
	if CP.CHAR then
		UpdateCharPlateName(CP)

		local itemInfo = CP.CHAR.frame_sdb_id and CP.CHAR.frame_sdb_id ~= 0 and System.GetItemInfo(CP.CHAR.frame_sdb_id);
		if itemInfo and itemInfo.web_icon_id then
			CP.ICON:SetIcon(itemInfo.web_icon_id);
		end

		-----In the future, if we have character portraits, we could put them here (have to also uncomment the portrait part of CharacterPlate_Create and the XML)
		--[[CP.PICTURE:Hide();
]]
		CP.GROUP:GetChild("leveltext"):SetText(Component.LookupText("PAPERDOLL_LEVEL_REQ",tostring(CP.CHAR.current_level)))
		CP.GROUP:GetChild("bigleveltext"):SetText(Component.LookupText("RS_LEVEL_X",tostring(CP.CHAR.current_level)))

		if CP.CHAR.deleted_at then
			CP.BACKGROUND:SetParam("hue",.45,.25)
			CP.BACKGROUND:SetParam("tint","#FF4444")
		else
			CP.BACKGROUND:SetParam("tint","#FFFFFF")
			if CP.selected then
				CP.BACKGROUND:SetParam("hue",.5723)
			else
				CP.BACKGROUND:SetParam("hue",0,.25)
			end
		end
		CP.GROUP:GetChild("levelbg"):Show()
		CP.BACKGROUND:SetTexture("charslot")
	else
		if CP.locked then--Not used anymore
			CP.NAME:SetTextKey("LOCKED_CHAR")
		else
			CP.GROUP:GetChild("leveltext"):SetTextKey("CREATE")
		end
		CP.GROUP:GetChild("dotdotdot"):Hide()
		CP.BACKGROUND:SetTexture("charslot_blank")
		CP.GROUP:GetChild("levelbg"):Hide()
		return
	end

	UpdateCharacterDeletionTime(CP)

	--[[if CP.selected then
		CharacterPlate_Select(CP, true)
	end]]
end

function SetEnterWorldButtonEnabled(enabled)
	ENTERWORLD_BTN:Enable(enabled)
	ENTERWORLD_BTN:SetParam("saturation",enabled and 1 or 0)
end

function CharacterPlate_Select(CP, state)
	if not CP then
		return nil
	end

	local delay = state and .125 or .25
	local a = state and 0 or 1
	local b = state and 1 or 0

	CP.NAME:ParamTo("alpha",a,delay)
	CP.GROUP:GetChild("dotdotdot"):ParamTo("alpha",a,delay)
	CP.BIGNAME:ParamTo("alpha",b,delay)
	CP.BIGNAME:Show()
	CP.GROUP:GetChild("leveltext"):ParamTo("alpha",a,delay)
	CP.GROUP:GetChild("bigleveltext"):ParamTo("alpha",b,delay)
	CP.selected = state
	if state then
		g_SelectedCP = CP
		CP.BACKGROUND:ParamTo("exposure",0,.15)

		DELETECHAR:SetParam("alpha",0)
		DELETECHAR:ParamTo("alpha",1,.25)
		UpdateDeleteChar(true)

		if CP.CHAR.deleted_at then
			SetEnterWorldButtonEnabled(false)
		else
			SetEnterWorldButtonEnabled(true)
			Component.SaveSetting("LastSelectedCharacterName",CP.CHAR.name)
		end

		OnCharacterSelect()
		AnimateBottomCharacterInfo()
	end
	CharacterPlate_Refresh(CP)
end


function ClearAll_CharacterPlates()
	for i=1, #w_CHARACTERPLATES do
		w_CHARACTERPLATES[i]:Destroy()
	end
	w_CHARACTERPLATES = {}
end

function CharacterPlateCheck_OnMouseDown(CP)
	if CP.CHAR == nil then
		if CP.locked then
			UnlockCharacterSlot()
		else
			CreateCharacter()
		end
	elseif not CP.selected then
		--System.PlaySound(CONSTANTS.SOUND_CLICK)
		CharacterPlate_Select(g_SelectedCP, false)
		CharacterPlate_Select(CP, true)
		CP:Refresh()
		RepositionCharacterSlots()
	end
end

------------------------- News Display -------------------------

function GetNews()
	local args = {
		resp = {
			news = {
























			}
		}

	}
	OnGetNewsResponse(args)
end

function OnGetNewsResponse(args)























end

function NewsPlate_Create()
	local GROUP = Component.CreateWidget("NewsPlate", FOSTER_CONTAINER)
	local NP = {
		-- Widgets
		GROUP = GROUP,

		ARROW = GROUP:GetChild("arrow"),
		TITLE = GROUP:GetChild("title"),
		TEXT = GROUP:GetChild("text"),
		LINK = GROUP:GetChild("link"),
		BUTTON = GROUP:GetChild("button"),
		
		address = nil,
		selected = false,

		-- Functions
		SetNews = NewsPlate_SetNews,
		Select = NewsPlate_Select,
		Destroy = NewsPlate_Destroy,
	
	}
	NP.ROW = RS_NEWS:AddRow(GROUP)
	NP.ROW:UpdateSize({height=52})
	
	--bind opening buttons to selecting the news
	--bind readMore buttons into getting to a link
	local function ffff()
		NewsPlate_Select(NP)
	end
	NP.BUTTON:BindEvent("OnSubmit", ffff)
	--NP.ARROW:BindEvent("OnSubmit", ffff)
	NP.BUTTON:BindEvent("OnMouseEnter",function()
		NP.GROUP:GetChild("titlebg"):ParamTo("exposure",1,.15)
	end)
	NP.BUTTON:BindEvent("OnMouseLeave",function()
		NP.GROUP:GetChild("titlebg"):ParamTo("exposure",0,.15)
	end)
	NP.LINK:BindEvent("OnSubmit", function()
		System.PopUrl(NP.address)
	end)
	
	table.insert(w_NEWSPLATES, NP)

	return NP
end

function NewsPlate_Destroy(NP)
	if NP.ROW then
		NP.ROW:Remove()
	end
	Component.RemoveWidget(NP.GROUP)
	
	NP = nil
end

function NewsPlate_SetNews(NP, news)

	NP.TITLE:SetText(news.name)
	NP.TEXT:SetText(news.text)
	NP.address = news.link
	
end

function NewsPlate_Select(NP)
	if not NP then
		return nil
	end

	local function fancyanim(current,final,shouldbeopening)--simple but fancy animation
		if NP.opening ~= shouldbeopening then return end
		if (shouldbeopening and final-current or current-final) < .5 then
			NP.ROW:UpdateSize({height=final})
		else
			current = current*.7+final*.3;
			NP.ROW:UpdateSize({height=current})
			callback(function()
				fancyanim(current,final,shouldbeopening)
			end,nil,.016)
		end
	end

	NP.selected = not NP.selected
	local bounds = NP.TEXT:GetTextDims();
	if NP.selected then
		--change length by extending it
		--log("EXPAND NEWS")

		NP.TEXT:ParamTo("alpha", 1.0, .125,"smooth");
		NP.LINK:SetParam("alpha", 0);
		NP.LINK:ParamTo("alpha", 1.0, .125,"smooth");
		NP.LINK:Show();
		NP.ARROW:ParamTo("rotation",1.57,.1);
		NP.LINK:SetDims("top:"..(bounds.height+94).."; height:_");

		NP.opening = true;

		fancyanim(52,bounds.height+132,true)

		--NP.ROW:UpdateSize({height=bounds.height+132})
	else
		--change length by contracting it
		NP.ARROW:ParamTo("rotation",0,.1);
		NP.TEXT:SetParam("alpha", 0);
		NP.LINK:Hide();
		--NP.ROW:UpdateSize({height=52})

		NP.opening = false;

		fancyanim(bounds.height+132,52,false)
	end
end

function ClearAll_NewsPlates()
	for i=1, #w_NEWSPLATES do
		w_NEWSPLATES[i]:Destroy()
	end
	w_NEWSPLATES = {}
end

------------------------- Zone List (for devs) -------------------------

function RequestZoneList()
	if not HTTP.IsRequestPending(g_ZoneListUrl) then
		local buildId = System.GetUniqueBuildID()
		if (System.GetCvar("zonelist.allbuilds") == "1") then
			buildId = ""
		end

		log("Zone list request to  "..g_ZoneListUrl.. "\n   with build id '"..buildId.."'");

		local request = {
			build=buildId
		};
		if (not HTTP.IssueRequest(g_ZoneListUrl, "post", request, OnZoneListResponse)) then
			Component.PostMessage("AccountLogin:AccountLogin", "authfail", tostring({message="System Call RPC Failed",status=0}));
			error("Could not request zones!");
		end
		if (g_logZoneRequest) then
			LogToScreen("Please Wait...");
		end
		cb_ZonePulse:Cancel()
	


	end
end











function AutoZonePulse()
	g_autoZonePulseKill = g_autoZonePulseKill - 1;
	if g_autoZonePulseKill >= 0 then
		if not HTTP.IsRequestPending(g_ZoneListUrl) and FRAME_PANEL:IsVisible() and g_ActiveMode ~= CONSTANTS.MODE_CHARDELETE then
			RequestZoneList();
		else
			cb_ZonePulse:Reschedule(CONSTANTS.ZONE_PULSE_PERIOD);
		end
	end
end

function OnZoneListResponse(resp, err)



	if (resp==nil) then
		LogToScreen("*** WARNING: Empty Response in ZoneList Response ***", "FF8000");
		warn("no response on OnZoneListResponse: "..tostring(err.message));
		if (g_releaseMode) then
			AutoZonePulse();
		else
			AutoZonePulse();
		end
		return;
	end
	if (resp.zone_list == nil) then
		LogToScreen("*** WARNING: Empty ZoneList in Response ***", "FF8000");
		if (err) then
			warn("no zones on OnZoneListResponse: "..tostring(err.message));
		else
			warn("no response, no error");
		end
		if (g_releaseMode) then
			AutoZonePulse();
		else
			AutoZonePulse();
		end
		return;
	end
	g_autoZonePulseKill = 3;
	if (g_logZoneRequest) then
		LogToScreen("Zones retrieved");
		g_logZoneRequest = false;
	end

	--CONNECT_BT:SetParam("alpha", 1.0);
	cb_ZonePulse:Cancel()
	if (not g_automatch) then
		cb_ZonePulse:Reschedule(CONSTANTS.ZONE_PULSE_PERIOD);
	end

	local newZones = resp.zone_list;





















	local lostZones, gainedZones, gainedZoneIdx = GetZonesDiff(newZones, d_zoneList);
	d_zoneList = newZones;

	for i = 1, #d_zoneList do
		local zone = d_zoneList[i];
		
		zone.match = tonumber(zone.match);
		zone.revision = tonumber(zone.revision);
		zone.protocol_version = tonumber(zone.protocol_version);
		
		-- populate defaults
		zone.zone_name = zone.zone_name or "unnamed";
		zone.owner = zone.owner or "???";
		zone.players = math.floor(zone.players or 0);

		local dispString = zone.zone_name;
		local tint = CONSTANTS.COMMON_COLOR;





















		zone.tint = tint;
		zone.label = dispString;






	end
	
	table.sort(d_zoneList, SortZones);
	
	-- zone scroll list
































	if (g_automatch and g_autoLogin) or g_pendingAutoEnter then
		g_pendingAutoEnter = false
		EnterWorld();
















	end
end





































------------------------- Character 3D Model and Information Display -------------------------

function OnCharacterSelect()
	local CHAR = g_SelectedCP.CHAR;
	
	local deleted = false
	if CHAR.deleted_at then
		deleted = true
	end

	UpdateDeleteChar()
	--ENTERWORLD_BTN:Disable(deleted)










	UpdatePaperdoll(CHAR)
end

local c_fontsizes = {7,8,9,10,11,12,13,15,16,17,18,20,23,25,30,33,35,40}--These are the Demi_# font sizes
local function getnextfontsize(p)--This will get the closest font size available
	if p > 40 then return 40 end
	for i = 1,#c_fontsizes-1 do
		if c_fontsizes[i] > p then
			return c_fontsizes[i+1]
		end
	end
	return c_fontsizes[#c_fontsizes]
end

function UpdatePaperdoll(characterInfo)
	local resinfo = System.GetResInfo()

	local itemInfo = (characterInfo.frame_sdb_id and characterInfo.frame_sdb_id ~= 0) and System.GetItemInfo(characterInfo.frame_sdb_id) or nil;
	if itemInfo and itemInfo.web_icon_id then
		PREVIEW_ICON:SetIcon(itemInfo.web_icon_id);
		PREVIEW_ICON:Show(true)
		local siz = resinfo.windowHeight*.2*.2;
		local icondim = tostring(siz)
		PREVIEW_ICON:SetDims("center-x:50%+2; height:"..icondim.."; width:"..icondim.."; top:41.46%"..tostring(-siz+1))--+"..tostring((c_BOTTOMICONOFFSETY[framename] or "")))
	else
		PREVIEW_ICON:Show(false)
	end

	local fontsize_name = getnextfontsize(resinfo.windowHeight*.2*.2)
	local fontsize_notname = getnextfontsize(fontsize_name*.5*.9)

	PREVIEW_NAME:SetText((characterInfo.name or ""):upper())
	PREVIEW_NAME:SetFont("Demi_"..tostring(fontsize_name))
	PREVIEW_LEVEL:SetText(tostring(characterInfo.current_level or 1))
	PREVIEW_LEVEL:SetFont("Demi_"..tostring(fontsize_notname))
	local framename = (itemInfo and itemInfo.name and itemInfo.name:upper()) or "BATTLEFRAME";
	PREVIEW_BATTLEFRAMENAME:SetText(framename)
	PREVIEW_BATTLEFRAMENAME:SetFont("Demi_"..tostring(fontsize_notname))

	PANEL_CHARPREVIEW:GetChild("BackgroundArt"):SetParam("hue",characterInfo.deleted_at and .45 or 0)
	PANEL_CHARPREVIEW:GetChild("BackgroundArt"):SetParam("tint",characterInfo.deleted_at and "#AA2222" or "#FFFFFF")
	--PANEL_CHARPREVIEW:GetChild("BackgroundArt"):SetParam("exposure",characterInfo.deleted_at and 1 or 0)

	local charactereliterank = characterInfo.elite_rank
	if not charactereliterank then
		Component.GetWidget("CharInfoEliteRank_Number"):SetParam("alpha",0)
		warn("Missing elite rank, expecting a non-negative integer or -1")
	elseif charactereliterank < 0 then
		Component.GetWidget("CharInfoEliteRank_Number"):SetParam("alpha",.2)
		Component.GetWidget("CharInfoEliteRank_Number"):SetText("0")
	else
		Component.GetWidget("CharInfoEliteRank_Number"):SetParam("alpha",1)
		Component.GetWidget("CharInfoEliteRank_Number"):SetText(tostring(charactereliterank))
	end




	if CHAR_MODEL == nil then
		CHAR_MODEL = SinLoadModel()
	end

	Sinvironment.LoadCharacterComponent(CHAR_MODEL, "main_armor", characterInfo.frame_sdb_id or 76331); --battleframe (ALWAYS LOAD THAT FIRST!)
	Sinvironment.SetCharacterFrameLevel(CHAR_MODEL, characterInfo.current_level or 1) 
	local charGender = characterInfo["current_gender"] or (characterInfo.gender == 1 and "female" or "male")
	Sinvironment.SetCharacterSex(CHAR_MODEL, charGender); --sex
	local visuals = characterInfo.visuals or {}
	local headId = (visuals.head and visuals.head.id and visuals.head.id > 0) and visuals.head.id or (characterInfo.gender == 1 and 10026 or 10002)
	Sinvironment.LoadCharacterComponent(CHAR_MODEL, "head", headId); --head
	local hair = { 0, 0 }
	if visuals.head_accessories then
		for slot=1,2 do
			if visuals.head_accessories[slot] and visuals.head_accessories[slot].id then
				hair[slot] = visuals.head_accessories[slot].id
			end
		end
	end
	if hair[1] == 0 then
		hair[1] = characterInfo.gender == 1 and 10113 or 10089
	end
	Sinvironment.LoadCharacterComponent(CHAR_MODEL, "head_accessory_a", hair[1]); --hair
	Sinvironment.LoadCharacterComponent(CHAR_MODEL, "head_accessory_b", hair[2]); -- facial hair

	local eyesId = (visuals.eyes and visuals.eyes.id and visuals.eyes.id > 0) and visuals.eyes.id or 10001
	Sinvironment.LoadCharacterEyes(CHAR_MODEL, eyesId);

	visuals.ornaments = visuals.ornaments or {}
	for slot=1,5 do
		if (visuals.ornaments[slot] and visuals.ornaments[slot].id) then
			Sinvironment.LoadCharacterOrnament(CHAR_MODEL, slot, visuals.ornaments[slot].id);
		else
			Sinvironment.LoadCharacterOrnament(CHAR_MODEL, slot, 0);
		end
	end

	local wp = {}
	if visuals.warpaint and type(visuals.warpaint) == "table" then
		for i=1,#visuals.warpaint do
			table.insert(wp, visuals.warpaint[i])
		end
	end
	while #wp < 7 do
		table.insert(wp, "#ffffff")
	end

	local sc_id = (visuals.skin_color and visuals.skin_color.id) or (characterInfo.gender == 1 and 118970 or 77178)
	local sc_col = (visuals.skin_color and visuals.skin_color.value and visuals.skin_color.value.color) or 4294967295

	local lc_id = (visuals.lip_color and visuals.lip_color.id) or 1
	local lc_col = (visuals.lip_color and visuals.lip_color.value and visuals.lip_color.value.color) or 4294967295

	local ec_id = (visuals.eye_color and visuals.eye_color.id) or (characterInfo.gender == 1 and 118980 or 77182)
	local ec_col = (visuals.eye_color and visuals.eye_color.value and visuals.eye_color.value.color) or 4294967295

	local hc_id = (visuals.hair_color and visuals.hair_color.id) or (characterInfo.gender == 1 and 77193 or 77187)
	local hc_col = (visuals.hair_color and visuals.hair_color.value and visuals.hair_color.value.color) or 4294967295

	local fhc_id = (visuals.facial_hair_color and visuals.facial_hair_color.id) or hc_id
	local fhc_col = (visuals.facial_hair_color and visuals.facial_hair_color.value and visuals.facial_hair_color.value.color) or hc_col

	local zones = {{
		zones = {
			armor_color_1 = { color = wp[1] },
			armor_color_2 = { color = wp[2] },
			armor_color_3 = { color = wp[3] },
			bodysuit_color_1 = { color = wp[4] },
			bodysuit_color_2 = { color = wp[5] },
			glow_color_1 = { color = wp[6] },
			glow_color_2 = { color = wp[7] },
			skin_color = { id = sc_id, color = sc_col },
			lip_color = { id = lc_id, color = lc_col },
			eye_color = { id = ec_id, color = ec_col },
			hair_color = { id = hc_id, color = hc_col },
			facial_hair_color = { id = fhc_id, color = fhc_col }
		}}
	}
	
	Sinvironment.SetCharacterWarpaint(CHAR_MODEL, zones) --skin, hair, battleframe, and eye color

	local static_patterns = {};
	if visuals.warpaint_patterns then
		for idx,pattern in pairs(visuals.warpaint_patterns) do
			if pattern and pattern.transform and pattern.sdb_id then
				local formatted_pattern = {
					matrix = pattern.transform,
					id = pattern.sdb_id,
					usage = pattern.usage,
				}
				table.insert(static_patterns, formatted_pattern);
			end
		end
	end

	Sinvironment.SetPatterns(CHAR_MODEL, static_patterns); -- warpaint patterns

	local static_decals = {};
	if visuals.decals then
		for idx,decal in pairs(visuals.decals) do
			if decal and decal.color and decal.transform and decal.sdb_id then
				local formatted_decal = {
					color = decal.color,
					matrix = decal.transform,
					id = decal.sdb_id,
				}
				table.insert(static_decals, formatted_decal);
			end
		end
	end
	Sinvironment.SetTattoos(CHAR_MODEL, static_decals, CONSTANTS.DECALTYPE_FRAME_DECAL); -- decals
end

-- Paperdoll
--local PAPERDOLL_RES_MULTI	= 1.2
--local c_PAPERDOLL_ROTATION = 15
--local c_PAPERDOLL_POSITION = {0, 0, 0}
--local c_PAPERDOLL_SCALE = 0.9
--local c_PAPERDOLL_EMOTE = "calm"

--call when you want the sinvironment to show
function SinLoad()
	Sinvironment.Activate(true)
	Sinvironment.LoadZone(SINZONE)
	Sinvironment.SetManualCamera({x=0,y=-4,z=2.9}, {x=0,y=0,z=2.4}, 3);
end

function SinUnload()
	Sinvironment.LoadZone(false)
	Sinvironment.Activate(false)
	if CHAR_MODEL then
		Sinvironment.RemoveModel(CHAR_MODEL) --model should be the player model you loaded initially from SinLoadModel
		CHAR_MODEL = nil
	end
end

function SinLoadModel()
	local model = Sinvironment.CreateModel("local_player")
	Sinvironment.SetModelScale(model, 1.0);
	Sinvironment.SetModelOrientation(model, {axis={x=0,y=0,z=1}, angle=180});
	Sinvironment.SetModelPosition(model, {x=0, y=-0.35, z=1.45})
	Sinvironment.EnableMouseFocus(model, false)
	Sinvironment.EnableSelectionHighlight(model, false)

	return model
end

------------------------- -------------------------

function OnEvent(args)
	if (args.type == "authfail") then
		ToggleShowMode(CONSTANTS.MODE_HIDE);
	elseif (args.type == "show") then
		ToggleShowMode(CONSTANTS.MODE_CHARLIST);
	elseif (args.type == "hide") then
		CloseSilently();
	elseif (args.type == "intro_squence_done") then
		if g_JoinWorldAfterIntro then
			g_JoinWorldAfterIntro = false
			JoinWorld();
		else
			PANEL_CHARPREVIEW:Show()
			PANEL_CHARNEWS:Show()



		end
	elseif args.type == "postcreate_done" then
		g_ignorelistcharactersresponse = false
		OnRefreshCharactersRequest()
	elseif args.type == "mode" then
		if args.data == "new_char" then
			CreateCharacter()
		elseif args.data == "del_char" then
			DeleteCharacter()
		elseif args.data == "cancel_delete" then
			OnCancelDelete()
		elseif args.data == "phoneauth" then
			ShowPhoneAuth()
		elseif args.data == "return_charlist" then
			ReturnToCharList()
		elseif args.data == "intro_movie" then
			PlayIntroSequence()
		elseif args.data == "logout" then
			TryLogout()
		end
	end
end

function OnCharacterCreateConclude(args)
	ShowWaitingScreen(false)
	g_intentToClose = false;
	g_ignorelistcharactersresponse = false

	if not args.newChar then
		System.PlaySound("Play_SpecialEventMusic_LoginScreen")
	end







	if (args.newChar) or #d_charList > 0 then
		callback(ToggleShowMode, CONSTANTS.MODE_CHARLIST, 0.2)
		g_autoCharName = args.newChar;
		g_autoCharId = nil;
		if args.newChar then
			Component.PostMessage("AccountLogin:AccountLogin", "mode", "play_postcreate")
		else
			OnRefreshCharactersRequest();
		end
	elseif (#d_charList == 0) then
		ToggleShowMode(CONSTANTS.MODE_HIDE);
		ExitToAccount();
	end
end

function CloseSilently()
	g_intentToClose = true;
	ToggleShowMode(CONSTANTS.MODE_HIDE);




end

function TryLogout()
	if g_Language ~= "zh" then
		ToggleShowMode(CONSTANTS.MODE_HIDE);
		ExitToAccount();
	end
end

function OnEscape()
	if DELETE_POPUP and DELETE_POPUP:IsOpen() then
		OnCancelDelete()
	elseif UNLOCK_POPUP and UNLOCK_POPUP:IsOpen() then
		OnCancelUnlock()
	elseif g_ActiveMode ~= CONSTANTS.MODE_CHARLIST then
		ToggleShowMode(CONSTANTS.MODE_CHARLIST)
	else
		TryLogout()
	end
end

function OnClose()
	if (not g_intentToClose) then
		ToggleShowMode(CONSTANTS.MODE_HIDE);
		ExitToAccount();
	end
	ShowNotice({show=false});
	g_intentToClose = false;
end

function ExitToAccount()




	
	System.Logout();
	ShowNotice({show=false});

	System.PlaySound(CONSTANTS.SOUND_BACK)
	Component.PostMessage("AccountLogin:AccountLogin", "mode", "show_login");
	Component.PostMessage("LoginBackground:Main", "button_mode", "login");
	cb_ZonePulse:Cancel()
end

-- FUNCTIONS
function ToggleShowMode(newMode)
	local oldMode = g_ActiveMode
	g_ignorelistcharactersresponse = false
	g_ActiveMode = newMode
	if oldMode == CONSTANTS.MODE_HIDE then
	elseif oldMode == CONSTANTS.MODE_CHARLIST then
		if newMode ~= CONSTANTS.MODE_PHONEAUTH and newMode ~= CONSTANTS.MODE_CHARLIST then
			SinUnload()
		end
		PANEL_CHARPREVIEW:ParamTo("alpha", 0, 0.2)
		PANEL_CHARPREVIEW:Show(false, 0.2)
		PANEL_CHARNEWS:ParamTo("alpha", 0, 0.2)
		PANEL_CHARNEWS:Show(false, 0.2)

		CAIS_GROUP:Show(false)
		EndWarningBlink()
	elseif oldMode == CONSTANTS.MODE_CHARDELETE then
	elseif oldMode == CONSTANTS.MODE_PHONEAUTH then
		PANEL_PHONEAUTH:ParamTo("alpha", 0, 0.2)
		PANEL_PHONEAUTH:Show(false, 0.2)
		MOUSEBLOCKER:Hide()
	end
	
	if (newMode == CONSTANTS.MODE_CHARLIST and not FRAME_PANEL:IsVisible()) then
		-- AUTOLOGIN HACKS
		-- PIN RECONSTRUCTION FIX (2026-09-19): This used to fall back to the
		-- literal string "Open World" whenever no -queue/-Queue launch
		-- argument was present, which is ALWAYS truthy in Lua. That made
		-- AutoLogin() fire unconditionally every single time the character
		-- list panel opened (including right after any disconnect/reconnect),
		-- silently queuing into Open World and calling EnterWorld() before
		-- the player ever got to see or use the character selection screen.
		-- Only auto-login when an explicit -queue/-Queue argument was passed.
		local q = System.GetArg("queue") or System.GetArg("Queue")
		if q then
			AutoLogin(q)
		end
		FRAME_PANEL:SetFocus()
	end
	if newMode == CONSTANTS.MODE_CHARLIST then
		if oldMode ~= CONSTANTS.MODE_PHONEAUTH and oldMode ~= CONSTANTS.MODE_CHARLIST then
			SinLoad()
		end
		if #d_charList == 0 then
			OnRefreshCharactersRequest()
		end
		-- Quick Show
		local delay = 0.2
		if oldMode == CONSTANTS.MODE_HIDE then
			delay = nil
		end
		PANEL_CHARPREVIEW:ParamTo("alpha", 1, 0.2, delay)
		PANEL_CHARPREVIEW:Show(true)

		--callback(function() ENTERWORLD_BTN:SetFocus() end, nil, 0.22)
		if( not g_devMode ) then
			Component.PostMessage("LoginBackground:Main", "button_mode", "zone_select_del")
		else
			Component.PostMessage("LoginBackground:Main", "button_mode", "zone_select_dev")
		end
	elseif newMode == CONSTANTS.MODE_CHARDELETE then
		Component.PostMessage("LoginBackground:Main", "button_mode", "char_delete")
		ShowNotice({show=false});
	elseif newMode == CONSTANTS.MODE_PHONEAUTH then
		PANEL_PHONEAUTH:ParamTo("alpha", 1, 0.2, 0.2)
		PANEL_PHONEAUTH:Show(true)
		MOUSEBLOCKER:Show();
	end
	
	FRAME_PANEL:ParamTo("alpha",newMode == CONSTANTS.MODE_HIDE and 0 or 1,.2)
end

function EnterWorld()
	EnterWorldSetting(false)
end

function EnterWorldDevNormal()
	EnterWorldSetting(true)
end

function EnterWorldSetting(devNormal)
	if g_enteringworld then return end

	SetEnterWorldButtonEnabled(false)

	local CHAR = g_SelectedCP.CHAR;
	System.SetCurrentCharacter(CHAR.guid);
	JoinWorld(devNormal)

	WebUpdateLanguage()
end


function WebUpdateLanguage()
	-- Update the player's account with the selected language
	local url = System.GetOperatorSetting("clientapi_host").."/api/v2/accounts/change_language";
	if (not HTTP.IsRequestPending(url)) then
		HTTP.IssueRequest(url, "POST", { language=g_Language }, nil ); -- no response needed
	end
end

function EnterWorldResp( resp, err )
	local intro_viewed = Component.GetSetting("intro_viewed")
	if( err ) then
		Component.PostMessage("AccountLogin:AccountLogin", "authfail", tostring(err));
	elseif( not intro_viewed or resp.count == 0 ) then
		g_JoinWorldAfterIntro = true
		Component.PostMessage("LoadingCinematic:MovieFrame", "intro_squence", Component.GetInfo()..":"..FRAME_PANEL:GetInfo());
		Component.SaveSetting( "intro_viewed", true );
	else
		JoinWorld();
	end
end


function JoinWorld(ignoreZone)
	if g_enteringworld then return end
	g_enteringworld = true
	SetEnterWorldButtonEnabled(false)
	local CHAR = g_SelectedCP and g_SelectedCP.CHAR;
	if not CHAR then
		g_enteringworld = false
		SetEnterWorldButtonEnabled(true)
		return
	end

	System.UseGtZone(1);
	g_automatch = AUTOMATCHES[1]
	g_autoLogin = true

	System.PlaySound(CONSTANTS.SOUND_CONFIRM);
	local zone = nil;
	local autologin = nil;
	local pveMatchmaking = false;

	if (g_automatch) then
		autologin = {zone_name="Nothing", queue=true};
		if (g_automatch.zone_name) then
			pveMatchmaking = true;
			zone = { matrix_url = nil, zone_name = g_automatch.zone_name };
			autologin.zone_name = g_automatch.zone_name;
			autologin.queue = false;
		end
	end

	System.SetCvar("automatchmake", "nil", true);

	if ( pveMatchmaking == false ) then
		if (autologin) then
			for i = 1, #d_zoneList do
				if (d_zoneList[i].zone_name == autologin.zone_name and d_zoneList[i].match == 0 and
					d_zoneList[i].protocol_version == System.GetProtocolVersion() and
					d_zoneList[i].revision == 0) then
					zone = d_zoneList[i];
					if (IsBuilder(zone.owner)) then
						break;
					end
				end
			end

			if ( zone == nil )then
				log("Could not find '"..autologin.zone_name.."' zone for automatchmaker")
				g_enteringworld = false
				SetEnterWorldButtonEnabled(true)
				return
			end
		else
			if ( zone == nil )then
				log("Could not connect : no zone selected");
				g_enteringworld = false
				SetEnterWorldButtonEnabled(true)
				return
			end
		end
	end




	cb_ZonePulse:Cancel()
	
	local matrix_url = (zone and zone.matrix_url) or (d_zoneList[1] and d_zoneList[1].matrix_url) or "127.0.0.1:25000"
	local eventArgs = {	dev_matrix_url=matrix_url,
						show=true,
						guid = CHAR.guid,
						name=CHAR.name,
						is_dev=CHAR.is_dev,
						race=CHAR.race,
						gender=CHAR.sex,
						retry=false
					}

	Component.GenerateEvent("MY_PRELOAD_EVENT", eventArgs );
	ShowWaitingScreen(true)
end


function AutoLogin(queueFor)
	if (queueFor) then
		FRAME_LOADING:Show(true);
		for i = 1, #AUTOMATCHES do
			if (AUTOMATCHES[i].name == queueFor) then
				if MATCH_LIST and MATCH_LIST.SetSelectedByIndex then
					MATCH_LIST:SetSelectedByIndex(i);
				end
				g_automatch = AUTOMATCHES[i];
				g_autoLogin = true;
				if (#d_zoneList >= 1) then
					EnterWorld();
				end
				break;
			end
		end
	end
end

function OnWaitingScreen(args)
	if args.type=="hide" and g_enteringworld then
		SetEnterWorldButtonEnabled(true)
		g_enteringworld = false
		c_spinnergroup:ParamTo("alpha", 0, 0.1)
		c_spinner:Stop()
	end
end

------------------------- Character Management -------------------------

function UnlockCharacterSlot()
	assert(g_locked_slot, "Can't show unlock slot prompt with no locked slot set")
	System.PlaySound("Play_UI_Beep_Short_02")
	MOUSEBLOCKER:Show()
	Component.PostMessage("LoginBackground:Main", "block_click")
	UNLOCK_POPUP:GetBody():GetChild("body"):GetChild("InsufficientFunds"):SetParam("alpha", 0)
	UNLOCK_POPUP:GetBody():GetChild("body"):GetChild("buttons"):GetChild("text"):SetText(tostring(g_rb_balance))
	local currencyName = Component.LookupText("REDBEANS")
	UNLOCK_POPUP:GetBody():GetChild("body"):GetChild("buttons"):GetChild("accept"):SetText(g_locked_slot.rb_cost.." "..currencyName)
	UNLOCK_POPUP:Open()
end

function OnCancelUnlock()
	UNLOCK_POPUP:Close()
	Component.PostMessage("LoginBackground:Main", "unblock_click")
	MOUSEBLOCKER:Hide()
end

function OnConfirmUnlock()
	assert(g_locked_slot, "Cannot unlock character slot, no locked slot set")
	if g_locked_slot.rb_cost > g_rb_balance then
		UNLOCK_POPUP:GetBody():GetChild("body"):GetChild("InsufficientFunds"):ParamTo("alpha", 1, 0.2)
	else
		UNLOCK_POPUP:Close()
		Component.PostMessage("LoginBackground:Main", "unblock_click")
		MOUSEBLOCKER:Hide()

		ShowWaitingScreen(true)
		--send web command to remove red beans
		HTTP.IssueRequest(System.GetOperatorSetting("clientapi_host").."/api/v2/accounts/character_slots", "POST", g_locked_slot, function(args, err) 
			if err then 
				local key = err.data.code;
				Component.GenerateEvent("MY_ERROR_FEEDBACK", {text=Component.LookupText(key), err=tostring(err)});
			else
				g_character_limit = g_character_limit+1
			end
			OnRefreshCharactersRequest()
		end)
	end
end


function CreateCharacter( arg )
	FRAME_PANEL:Show(false, 0.2)
	if (Component.PostMessage("CharacterCreation:Main", "open")) then
		FRAME_LOADING:Show(false);
		CloseSilently();
		ShowWaitingScreen(true)
		Component.PostMessage("LoginBackground:Main", "button_mode", "char_create");
		g_ignorelistcharactersresponse = true
		ENTERWORLD_BTN:Disable()
	end
end

function RestoreCharacter()
	if g_temporarilydisablerestore then return end
	g_temporarilydisablerestore = true
	--do something with this, like send info to web
	System.PlaySound("Play_UI_Beep_Short_02")
	ShowWaitingScreen(true)
	HTTP.IssueRequest(System.GetOperatorSetting("clientapi_host").."/api/v2/characters/"..g_SelectedCP.CHAR.character_guid.."/undelete", "POST", nil, function(args, err) 
		if err then 
			ShowWaitingScreen(false)
			local text = err.data and err.data.code and Component.LookupText(err.data.code) or "CONNECTION_LOST";
			Component.GenerateEvent("MY_ERROR_FEEDBACK", {text=text, err=tostring(err)});
		end 
		OnRefreshCharactersRequest()
	end)
end

function ToggleDeleteCharacter()
	if g_SelectedCP.CHAR.deleted_at then
		RestoreCharacter()
	else
		DeleteCharacter()
	end
end

function DeleteCharacter()
	System.PlaySound("Play_UI_Beep_Short_02")
	MOUSEBLOCKER:Show()
	Component.PostMessage("LoginBackground:Main", "block_click")
	DELETE_POPUP:Open()
	DELETE_POPUP:GetBody():GetChild("body"):GetChild("text"):SetText(Component.LookupText("DELETE_CHARACTER_CONFIRM", g_SelectedCP.CHAR.name))
end

function OnCancelDelete()
	DELETE_POPUP:Close()
	Component.PostMessage("LoginBackground:Main", "unblock_click")
	MOUSEBLOCKER:Hide()
end

function OnConfirmDelete()
	assert(DELETE_POPUP:IsOpen(), "Attempted to delete character without a confirm dialog!")
	DELETE_POPUP:Close()
	Component.PostMessage("LoginBackground:Main", "unblock_click")
	MOUSEBLOCKER:Hide()
	if not HTTP.IsRequestPending() then
		ShowWaitingScreen(true)
		System.PlaySound(CONSTANTS.SOUND_CONFIRM);
		--log("deleting "..g_SelectedCP.CHAR.name);
		if (not HTTP.IssueRequest(System.GetOperatorSetting("clientapi_host").."/api/v1/characters/"..g_SelectedCP.CHAR.guid.."/delete", "POST",{}, OnDeleteCharactersResponse)) then
			Component.PostMessage("AccountLogin:AccountLogin", "authfail", tostring({message="System Call RPC Failed",status=0}));
		end
	end
end

function OnDeleteCharactersResponse(args, err)
	if err then
		ShowWaitingScreen(false)
		--[[ Expected errors (for Centipede):
			"ERR_CHAR_NOT_FOUND", 404 - Can't find a character with that GUID
			"ERR_CHAR_DELETED", 500 - Character is already marked as deleted
			"ERR_CANNOT_DELETE_COMMANDER", 400 - Character is currently the commander of an army
		--]]
		local text = err.data and err.data.code and Component.LookupText(err.data.code) or "CONNECTION_LOST";--To prevent the script from breaking when network connection is lost for about 20 seconds
		Component.GenerateEvent("MY_ERROR_FEEDBACK", {text = text, err=tostring(err)});
	end
	OnRefreshCharactersRequest()
end

function DeleteCharacter_TextChange(TIF)
	if unicode.lower(TIF:GetText()) == unicode.lower(DELETE_CONFIRMATION_WORD) then	-- uncased comparison
		-- Enable Button
		DELETE_BTN:Enable()
		DELETE_BTN:ParamTo("tint", "#8E0909", 0)
		return
	elseif (DELETE_BTN:IsEnabled()) then
		-- Disable Button
		DELETE_BTN:Disable()
		DELETE_BTN:ParamTo("tint", "#707070", 0)
	end
end

function ReturnToCharList()
	System.PlaySound(CONSTANTS.SOUND_BACK)
	ToggleShowMode(CONSTANTS.MODE_CHARLIST)
end

------------------------- Zones (for devs) -------------------------

function SortZones(zoneA, zoneB)































































	return false;
end

function IsBuilder(owner)
	for i = 1, #CONSTANTS.COMMON_OWNER do
		if (owner == CONSTANTS.COMMON_OWNER[i]) then
			return true;
		end
	end
	return false;
end

function IsSameEnvironment(build)
	local env = System.GetEnvironment();
	if (env == "_custom") then
		env = "prognew";	-- assume custom builds are from here
	end
	return unicode.find(build, env);
end

function GetZonesDiff(newList, oldList)
	local lostZones = {};
	local gainedZones = {};
	local gainedZoneIdx = -1;

	-- copy oldList; assume they are all lost
	for i = 1, #oldList do
		lostZones[i] = oldList[i];
	end

	for i = 1, #newList do
		local found = false;
		for j = 1, #lostZones do
			if (isequal(lostZones[j].matrix_url, newList[i].matrix_url)) then
				-- undo assumption
				found = true;
				table.remove(lostZones, j);
				break;
			end
		end
		if (not found) then
			gainedZones[#gainedZones+1] = newList[i];
			gainedZoneIdx = i;
		end
	end

	return lostZones, gainedZones, gainedZoneIdx;
end

function LogToScreen(msg, color)














	log(msg);

end




















































































































function OnLoginFailure( args )
	local text = Component.LookupText("MATRIX_DISCONNECT").."\n"..args.reason ;
	ShowNotice({show=true, text=text, tint="#FF0000", glow="10440000", flicker=true, fade=false});
end

function HandleEvent( arg )
	if( arg.type == "firstlogin_done" ) then
		JoinWorld();
	elseif(arg.type == "char_request")then
		OnRefreshCharactersRequest();





	end
end

function PlayIntroSequence()
	-- HACK to get the webpage to display
	local CHAR = g_SelectedCP.CHAR;
	System.SetCurrentCharacter(CHAR.guid);
	PANEL_CHARPREVIEW:Hide()
	PANEL_CHARNEWS:Hide()



	Component.PostMessage("LoadingCinematic:MovieFrame", "intro_squence", Component.GetInfo()..":"..FRAME_PANEL:GetInfo());
	Component.SaveSetting( "intro_viewed", true );
end

function ShowWaitingScreen(show)
	c_spinnergroup:Show();
	if (show) then
		Component.GenerateEvent("MY_WAITNG_SCREEN", {type="show"});
		c_spinnergroup:ParamTo("alpha", 1, 0.2, 1, "ease-in")
		c_spinner:Play()
	else
		Component.GenerateEvent("MY_WAITNG_SCREEN", {type="hide"});
		c_spinnergroup:ParamTo("alpha", 0, 0.1)
		c_spinner:Stop()
	end
end













------------------
-- Zone Select Notice --
------------------
function ShowNotice(params)
	local dur = 0.2
	if params.show then
		local Tint = params.tint or "#FFFFFF"
		local Glow = params.glow or "#000000"
		
		if params.textkey then
			NOTICE_TEXT:SetTextKey(params.textkey)
		elseif params.text then
			NOTICE_TEXT:SetText(params.text)
		end
		NOTICE_TEXT:SetTextColor(Tint)
		NOTICE_TEXT:SetParam("glow", Glow)
		
		if params.flicker then
			for i=1,2 do
				NOTICE_TEXT:QueueParam("alpha", 1, 0.05)
				NOTICE_TEXT:QueueParam("alpha", 0.7, 0.05)
			end
		end

		NOTICE_TEXT:QueueParam("alpha", 1, 0.25, "ease-out")

		local bounds = NOTICE_TEXT:GetTextDims();
		WARNING_GROUP:Show(true)
		WARNING_GROUP:ParamTo("alpha", 1, dur)
		local height = (bounds.height+229)+16;
		WARNING_GROUP:MoveTo("top:28.09%+219; bottom:28.09%+"..height, dur)
		
		if params.fade then
			-- Fadeout
			WARNING_GROUP:QueueParam("alpha", 0, 1, 12, "ease-in")
		end
	else
		NOTICE_TEXT:ParamTo("alpha", 0, 0.1)
		WARNING_GROUP:ParamTo("alpha", 0, dur)
	end
end


-- Copied from Account Login
-- TODO: Move into Shared
--------------------------
-- TextInputField (TIF) --
--------------------------
function SetupTextInputField(WIDGET, args)
	--[[ possible args:
		.art		= bool; will hide the border art if false
		.region		= string; will override the border art's texture region
		.OnSubmit	= this function will be called when the user triggers a Submit
		.OnTextChange = this function will be called when the text field changes
		.masked		= bool; will mask password as asterisks
		.whitespace	= bool; will disallow whitespace inputs if false
	--]]
	local TIF = {
		GROUP = WIDGET,
		ART = WIDGET:GetChild("FramingArt"),
		PROMPT = WIDGET:GetChild("EmptyPrompt"),
		TEXT_INPUT = WIDGET:GetChild("TextInput"),
		EDGE_GLOW = WIDGET:GetChild("EdgeGlow"),
		hasFocus = false,
	};
	-- override region
	if (args.region) then
		TIF.ART:SetRegion(args.region);
	end
	
	-- set prompt text
	TIF.PROMPT:SetText(args.prompt or Component.LookupText(WIDGET:GetTag()));
	
	-- params
	TIF.ART:Show(args.art ~= false);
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
		System.PlaySound(CONSTANTS.SOUND_KEYSTROKE);
		if (args.OnTextChange) then
			args.OnTextChange(TIF, p.user);
		end
		UpdatePromptOpacity();
	end);
	
	if (args.OnSubmit) then
		TIF.TEXT_INPUT:BindEvent("OnSubmit", args.OnSubmit);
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

------------------------- Phone Authenticator -------------------------

function ShowPhoneAuth()
	ToggleShowMode(CONSTANTS.MODE_PHONEAUTH)
	--NEWCODE_BTN:Enable()
	--NEWCODE_BTN:Pulse(3)
end


function EmailTotp(button)
	-- disable the email button
	System.PlaySound("Play_UI_Beep_Short_02")
	button:Disable();
	
	local url = System.GetOperatorSetting("clientapi_host").."/api/v2/accounts/email_totp";
	if (not HTTP.IssueRequest(url, "post", {}, function(data, error) OnEmailComplete(button, data, err) end, true ) ) then
		warn("Could not post request to create account");
		return;
	end
end

function OnEmailComplete(button, data, err)
	if err then
		-- re-enable the button
		button:Enable();
		button:SetTextKey("EMAIL_TOTP_CODE");
		button:SetFont("Demi_13")

		local key = err.data.code;
		Component.GenerateEvent("MY_ERROR_FEEDBACK", {text=Component.LookupText(key), err=tostring(err)});
	else
		--Show "Check your email" text
		local text = Component.GetWidget("EmailSuccess")
		text:Show()
		text:SetParam("alpha",1)
	end
end

