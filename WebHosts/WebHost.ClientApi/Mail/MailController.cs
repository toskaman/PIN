#nullable enable
#pragma warning disable SA1500, SA1503, SA1513

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Mail.Models;

namespace WebHost.ClientApi.Mail;

[ApiController]
public class MailController : ControllerBase
{

    [Route("api/v2/characters/{characterId}/mail")]
    [HttpGet]
    [Produces("application/json")]
    public object GetMail(string characterId, [FromQuery] int page = 1)
    {
        if (string.IsNullOrEmpty(characterId))
        {
            return new { count = 0, results = Array.Empty<MailMessage>() };
        }

        var messages = GetOrCreateMailbox(characterId);
        int pageSize = 100;
        var paged = messages.Skip((Math.Max(1, page) - 1) * pageSize).Take(pageSize).ToList();

        return new Models.Mail
        {
            Count = (uint)messages.Count,
            Results = paged.ToArray()
        };
    }

    [Route("api/v2/characters/{characterId}/mail/{messageId:long}")]
    [HttpGet]
    [Produces("application/json")]
    public object GetMailMessage(string characterId, uint messageId)
    {
        var messages = GetOrCreateMailbox(characterId);
        var msg = messages.FirstOrDefault(m => m.Id == messageId);
        if (msg == null) return NotFound();
        return msg;
    }

    private const uint CrystiteResourceId = 10;
    private readonly Characters.ICharactersRepository _charactersRepository;

    public MailController(Characters.ICharactersRepository? charactersRepository = null)
    {
        _charactersRepository = charactersRepository ?? new Characters.CharactersRepository();
    }

    [Route("api/v2/characters/{characterId}/mail/{messageId:long}/claim_attachments")]
    [HttpPost]
    [Produces("application/json")]
    public object ClaimAttachments(string characterId, uint messageId)
    {
        return MailStore.WithMailboxLock(characterId, CreateHistoricalMailbox,
            messages => ClaimAttachmentsLocked(characterId, messageId, messages));
    }

    private object ClaimAttachmentsLocked(string characterId, uint messageId, List<MailMessage> messages)
    {
        var msg = messages.FirstOrDefault(m => m.Id == messageId);
        if (msg == null) return NotFound();

        if (!ulong.TryParse(characterId, out var charGuid)) return BadRequest();
        var character = _charactersRepository.GetCharacter(charGuid);
        if (character == null) return NotFound();
        if (msg.Attachments is not MailAttachments[] atts) return BadRequest();

        // PIN RECONSTRUCTION FIX (BUG-0084, 2026-09-22): claiming mail attachments only ever
        // flipped each MailAttachments.Claimed flag and zeroed AttachmentCount - it never
        // actually granted the crystite, resources, or items to the character. Every
        // "Redeem All" / "Claim" click in the Mailbox UI silently discarded the reward with
        // an apparently-successful response. This WebHost is a separate process from
        // GameServer, so the reward is applied the same way ManufacturingController.
        // SalvageItem crosses that boundary: through ICharactersRepository, which reads and
        // writes the same characters.json GameServer's CharacterInventory loads from.
        foreach (var a in atts)
        {
            if (a.Claimed) continue;
            bool granted;

            // QA 2026-10-08 (15.10): an online character's inventory lives in the game server; writing characters.json
            // here was overwritten by its next save (claim marked done, reward lost). Grant through the game server
            // first and only fall back to the file when the character is offline.
            var live = Services.TransactionBridgeClient.IsGameServerAlive()
                ? Services.TransactionBridgeClient.GrantItem(charGuid, a.ItemSdbId, a.Quantity, a.ItemId ?? 0)
                : null;
            if (live != null && live.Success)
            {
                granted = true;
            }
            else if (live != null && live.Code != "ERR_NOT_CONNECTED" && live.Code != "ERR_GAME_SERVER_UNAVAILABLE")
            {
                return StatusCode(500, new { code = live.Code, message = live.Message });
            }
            else if (a.ItemSdbId == CrystiteResourceId)
            {
                if ((ulong)character.Crystite + a.Quantity > uint.MaxValue)
                {
                    return BadRequest(new { code = "ERR_MAIL_REWARD_OVERFLOW" });
                }
                granted = _charactersRepository.UpdateCurrencies(charGuid, character.Crystite + a.Quantity, character.RedBeans);
            }
            else if (a.ItemId is ulong existingItemId && existingItemId != 0)
            {
                // Already-instanced item (e.g. a specific piece of gear) - add it as-is.
                granted = _charactersRepository.AddBagItem(charGuid, new Characters.Models.Items
                {
                    ItemId = existingItemId,
                    ItemSdbId = a.ItemSdbId,
                    OwnerGuid = charGuid,
                    CharacterGuid = charGuid,
                    TypeCode = 244,
                    Quality = 500,
                    BoundToOwner = true,
                    CreatedAt = DateTime.UtcNow.ToString("o"),
                    UpdatedAt = DateTime.UtcNow.ToString("o"),
                    Durability = new Characters.Models.Durability { Current = 1000, Pool = 0 }
                });
            }
            else
            {
                // Fungible reward with no item instance (boosts, consumable stacks) -
                // stack it into Resources the same way SalvageItem does for byproducts.
                var existing = character.Resources?.FirstOrDefault(r => r.ItemSdbId == a.ItemSdbId);
                uint oldQuantity = existing?.Quantity ?? 0;
                if ((ulong)oldQuantity + a.Quantity > uint.MaxValue)
                {
                    return BadRequest(new { code = "ERR_MAIL_REWARD_OVERFLOW" });
                }
                Characters.Models.Resources? added = null;
                if (existing != null)
                {
                    existing.Quantity += a.Quantity;
                }
                else
                {
                    character.Resources ??= new List<Characters.Models.Resources>();
                    added = new Characters.Models.Resources { ItemSdbId = a.ItemSdbId, Quantity = a.Quantity };
                    character.Resources.Add(added);
                }
                granted = _charactersRepository.UpdateCurrencies(charGuid, character.Crystite, character.RedBeans);
                if (!granted)
                {
                    if (existing != null) existing.Quantity = oldQuantity;
                    if (added != null) character.Resources.Remove(added);
                }
            }
            if (!granted)
            {
                return StatusCode(500, new { code = "ERR_MAIL_REWARD_GRANT_FAILED" });
            }
            // Persist each successful grant before moving on. A later rejected
            // attachment stays pending without making earlier rewards repeatable.
            a.Claimed = true;
            msg.AttachmentCount = (uint)atts.Count(attachment => !attachment.Claimed);
            MailStore.Save(characterId);
        }
        msg.AttachmentCount = 0;
        MailStore.Save(characterId);

        return new
        {
            id = msg.Id,
            attachment_count = 0,
            attachments = msg.Attachments
        };
    }

    [Route("api/v2/characters/{characterId}/mail/{messageId:long}/delete")]
    [HttpPost]
    [Produces("application/json")]
    public object DeleteMail(string characterId, uint messageId)
    {
        var messages = GetOrCreateMailbox(characterId);
        lock (messages) messages.RemoveAll(m => m.Id == messageId);
        MailStore.Save(characterId);
        return new { success = true, id = messageId };
    }

    [Route("api/v2/characters/{characterId}/mail/{messageId:long}/mark_read")]
    [HttpPost]
    [Produces("application/json")]
    public object MarkRead(string characterId, uint messageId)
    {
        var messages = GetOrCreateMailbox(characterId);
        var msg = messages.FirstOrDefault(m => m.Id == messageId);
        if (msg != null) msg.Unread = false;
        MailStore.Save(characterId);
        return new { success = true, id = messageId };
    }

    [Route("api/v2/characters/{characterId}/mail/batch/delete")]
    [HttpPost]
    [Produces("application/json")]
    public object BatchDelete(string characterId, [FromBody] BatchMailReq? req)
    {
        if (req?.MessageIds != null && req.MessageIds.Count > 0)
        {
            var ids = req.MessageIds.Select(s => uint.TryParse(s, out var id) ? id : 0).ToHashSet();
            var messages = GetOrCreateMailbox(characterId);
            lock (messages) messages.RemoveAll(m => ids.Contains(m.Id));
            MailStore.Save(characterId);
        }
        return new { success = true };
    }

    [Route("api/v2/characters/{characterId}/mail/batch/mark_read")]
    [HttpPost]
    [Produces("application/json")]
    public object BatchMarkRead(string characterId, [FromBody] BatchMailReq? req)
    {
        if (req?.MessageIds != null && req.MessageIds.Count > 0)
        {
            var ids = req.MessageIds.Select(s => uint.TryParse(s, out var id) ? id : 0).ToHashSet();
            var messages = GetOrCreateMailbox(characterId);
            foreach (var m in messages.Where(m => ids.Contains(m.Id))) m.Unread = false;
            MailStore.Save(characterId);
        }
        return new { success = true };
    }

    [Route("api/v2/characters/{characterId}/mail/mail_check")]
    [HttpPost]
    [Produces("application/json")]
    public object MailCheck(string characterId, [FromBody] MailCheckReq? req)
    {
        return new { can_mail = true, can_attach = true, attachment_limit = 5 };
    }

    private static List<MailMessage> GetOrCreateMailbox(string characterId)
    {
        return MailStore.GetOrCreate(characterId, CreateHistoricalMailbox);
    }

    private static List<MailMessage> CreateHistoricalMailbox()
    {
        return new List<MailMessage>
        {
            new() { Id = 10010, Subject = "Welcome to Copacabana!", SenderGuid = 831, SenderName = "Teobalde Palmeiro", Body = @"Welcome to Copacabana, ARES pilot! You might recognize this as that acclaimed vacation hotspot from Fortaleza’s tour books; unfortunately, after the Arclight crash, the resort has had to expand to accommodate refugees as well as its stranded vacationers, which are comprised of mostly young foreigners and Brazilian natives.

In addition to being a cozy haven for civilians, Copa has also become home to a number of Accord military facilities—and seeing as it’s about as far from the front lines as a person can get, it isn’t rare to see injured Accord personnel making use of the fine medical care provided by our own Accord Rehabilitation Services. If you find yourself short on crystite, the military presence also makes it a prime place to earn money fixing crashed Thumpers and LGVs for the war effort. However, the wildlife out here isn’t as tame as it used to be, so be sure never to wander off unarmed! All things considered, we hope your time at Copacabana is as wonderful and infection-free as possible.

-- Mayor Teobalde Palmeiro", Unread = true, MailType = "mail", CreatedAt = 1406600000, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10007, Subject = "You're level 10", SenderGuid = 22, SenderName = "Necronus", Body = "Go to the next area .....", Unread = true, MailType = "mail", CreatedAt = 1406600100, AttachmentCount = 2, Attachments = new MailAttachments[] { new() { ItemSdbId = 10, Quantity = 60, Claimed = false }, new() { ItemSdbId = 56, Quantity = 1, Claimed = false } } },
            new() { Id = 10011, Subject = "A MESSAGE FROM OMNIDYNE-M", SenderGuid = 1431, SenderName = "Omnidyne-M Rep", Body = @"In the face of budget cuts to the eco-projects at Northern Shores, Omnidyne-M is pleased to announce its support of the continued operations at the Hydrocore Research Facility, as we understand that scientific research is the foundation of progress. We would like to recognize one Hydrocore scientist in particular, Science Officer Barness, who has already made groundbreaking findings in her studies of the local Melding Wall. Her dedication and the aid of her willing volunteers are bringing us one step closer to understanding this unknown entity.

Visitors to Hydrocore have the opportunity to test a number of our exciting prototype projects, all built with the pilot in mind. Enjoy the scenic surroundings, boasting such creatures as the majestic nautilus, the inexplicable culex, a plethora of aranha and skivers, all perfect targets for testing our state-of-the-art weapon upgrades. However, we ask that you exercise caution when approaching nearby campfires, as these often belong to the local Black Hills Gang bandits, whose behaviors are not endorsed by Omnidyne-M or its affiliates.

We appreciate your patronage and encourage you to stop and chat with one of our helpful representatives. Omnidyne-M: Charge Forward.

-- Omnidyne-M", Unread = true, MailType = "mail", CreatedAt = 1406600200, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10012, Subject = "Orders: Thump Dump Dispatch", SenderGuid = 1374, SenderName = "Sergeant Lewis", Body = @"Heard you’re headed to Thump Dump. It might look like an old junkyard, but consider it the most important post on this side of the Atlantic. It’s New Eden’s last resource-gathering-and-refining facility, and it’s essential to maintaining Accord operations. Virtually every thumper is launched and received here, so it’s best we keep it out of Chosen hands.

Things to look out for: clever bandits, they’ve made a sport of taking advantage of idiot recruits; carnivores like wargrim and the kestrels, who can and will rip you to pieces; most of all, try not to upset the brontodons: they’re big, mean, and hard as hell to kill. I’m forwarding your details on to Captain Patel; I heard the local Black Hills Gang has been giving him trouble. Don’t make me regret the recommendation, merc.

-- Sergeant Lewis", Unread = true, MailType = "mail", CreatedAt = 1406600300, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10013, Subject = "Welcome to Cerrado Plains", SenderGuid = 629, SenderName = "Corporal Garland", Body = @"Captain Patel charged me with introducing you to this desolate wasteland, AKA Cerrado Plains. Did you know it used to be a nature preserve? Story goes that the food shortage after M-day led to a spike in poaching, which wiped out most of the wildlife. Except the hissers, unfortunately. It’s funny—hissers were actually brought down from Alpha Prime to take care of our aranha problem, being the aranhas’ natural predator, but that didn’t exactly go as planned—we pretty much just ended up with a second (bigger, more obnoxious) infestation.

The poachers are still a problem, even with the game thinning out, not to mention other predators still roaming the hills. This region is the main resource passage between Thump Dump and Trans Hub, so the more hostiles we can take out, the faster the Accord gets their shipments on time. Captain Patel says you’re the pilot for the job. If you want to help, come find me.

-- Corporal Garland", Unread = true, MailType = "mail", CreatedAt = 1406600400, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10014, Subject = "Greetings from Nutretic Processing", SenderGuid = 2260, SenderName = "Yukiko Akiyama", Body = @"Greetings, ARES Pilot. It is my honor to welcome you to Nutretic Processing, the #1 supplier of foodstuffs in all of New Eden. Though you have surely enjoyed Nutretic’s delicious protein crisps, calorie wafers, and Nutripaste, chances are you’re unfamiliar with our history. As the dust settled after M-Day, it was our founder who committed his business expertise and wealth to the construction of Nutretic Processing. It was his deal with Consul Nostromo during the food shortage that allowed us to provide all people access to quality nourishment, and every day we improve our formula to maximize taste, texture, and caloric output.

We regret to inform you that not everyone appreciates Nutretic’s contributions. A recent “information leak” has led local rebels to begin sabotaging our shipments, and we would like avoid the intrusive arm of the Accord-formal in dealing with the situation. This in addition to the prevalence of nearby Melding Tornados has prompted us to reach out to ARES Pilots like yourself, who operate discretely. You will be interfacing primarily with our local shipping manager, Pankrati “Grizli” Mikhailov, and Chief of Security Delgado, who will provide details on where aid is most needed. Your time is appreciated.

-- Yukiko Akiyama, Nutretic PR", Unread = true, MailType = "mail", CreatedAt = 1406600500, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10016, Subject = "Hey 35", SenderGuid = 1511, SenderName = "Capt. Hudson Fuller", Body = @"I see you’ve made it to Trans Hub Central Command. If you’re confused by the signage, don’t be—the place was called Kearney Transit Station until the Arclight crash. Since then we’ve retrofitted the station with the necessary facilities to command the ongoing war effort. Some of the materials came from the hub of the Arclight itself. Now and again even Consul Nostromo makes a local appearance, but I wouldn’t press your luck. You’ll have your hands full with beating Chosen away from our sensitive hardware, not to mention taking care of the Anti-Accord rebels that seem intent on making their presence known. Aside from them you’ve got the usual works: bandits, kestrals, aranha, you name it, we got it. We could use all the guns we can get.

If you find yourself with time on your hands, come see me. We’ve been having issues with the local SIN and I could use your operator’s expertise. Good to see you holding it together, 35.

-- Captain Fuller", Unread = true, MailType = "mail", CreatedAt = 1406600600, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10018, Subject = "Salutations", SenderGuid = 1321, SenderName = "Science OFC Nakamura", Body = @"To the ARES pilot fortunate enough to be called to Broken Shores: good for you. The nature of our work makes entrance to the premises permitted mostly on a need-to-access basis. There was a point where our center was even led by Dr. Mitra Bathsheba, inventor of Arcfolding technology—oh how the funding poured in...

Sadly, the glory days are long over. We still do our work, but on a shoestring budget while swatting culex off our test samples. Security is lax at best, what with the Chosen War calling all of our able-bodied men to the frontlines, but we still have things that need protecting. That large piece of alien tech, for example. Come see me for details; and while you’re around, help Sergeant Wilcox with our culex problem, it’s becoming an infestation. My gratitude in advance.

-- Science Officer Nakamura", Unread = true, MailType = "mail", CreatedAt = 1406600700, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10020, Subject = "Holmgang Tournament!", SenderGuid = 2261, SenderName = "Holmgang Recruiter", Body = @"You there! Are you feeling brave? Have you exterminated your share of Chosen? Then you could be our next Holmgang Champion! You’ll come face-to-face with long-time winners like Glass Mo, Bald Bully, the Markstwins, Van Uzi, and our current masked champion, El Terremoto! You might even get the chance to meet our most successful Holmganger, the Texan with a personality that’ll knock your teeth in, Mr. Mustang himself! Train in the most interesting and exciting part of New Eden, Sunken Harbor, the city of wild possibilities: the only place where the parties happen in hollow ships, people can win money watching the sports they love, and the lightshows never have to end. So ditch the quiet Copa life and learn how to live on the edge—the Holmgang Tournament is a glider away!

-- Holmgang Recruitment Initiative", Unread = true, MailType = "mail", CreatedAt = 1406600800, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10021, Subject = "Assistance Required", SenderGuid = 556, SenderName = "Accord Command", Body = @"We need someone to assess the situation in Stonewall. The town was abandoned suddenly six months after M-Day, with many people reported missing; although there were no signs of the missing residents, a high number of Carcasses were caught and terminated in the area following the abandonment, leading our investigators to believe that many inhabitants were devoured by Melding creatures. Since then we’ve advised civilians to stay clear of the area. However, with Shanty Town at its population limit, we would like to reevaluate Stonewall’s potential for human settlement.

Unfortunately, with the wildlife in Stonewall overgrown and the area currently overrun by bandits, even a small scale civilian relocation at this time would be irresponsible. However, a number of farmers have already insisted on returning to the area; help them reclaim the territory and we’ll be able to evaluate how well others would do in the environment. If any rebels give you trouble, don’t hesitate to show them what the Accord is made of.

-- Accord Command", Unread = true, MailType = "mail", CreatedAt = 1406600900, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10022, Subject = "Heads Up", SenderGuid = 1511, SenderName = "Capt. Hudson Fuller", Body = @"35—I know you’re valuable out in the field, but there’s a crisis brewing in Shanty Town that could use your attention. It’s the most crowded of any New Eden settlement, populated mostly by impoverished citizens; the town itself isn’t much more than a collection of shanty houses rusted together, so you only live there if you have to. It’s become a den of SIN hack trade and scavengers, making it a perfect stronghold for the rebels. Lieutenant Sharpe has been reporting an increasing amount of rebel activity in the area and it’s beginning to look like an uprising. We need to stop this, now, before this war has a domestic front.

Rumors have been spreading that the rebels are planning an attack on Nutretic. I don’t know what kind of statement they’re trying to send or who’s feeding them information, but the results of their success would be catastrophic. If a large enough shipment is compromised thousands of people could starve, and if the facility is lost, we’ll be facing a famine that could put us all in jeopardy. Squash this plot before it leaves Shanty Town and maybe we can knock these rebels down a peg. Don’t let me down, pilot.

-- Captain Fuller", Unread = true, MailType = "mail", CreatedAt = 1406601000, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10026, Subject = "Howdy ARES 35", SenderGuid = 1607, SenderName = "Sheriff Fairuza Nasseri", Body = @"I’ve heard plenty of good things about you, ARES 35. I think you’ve earned a sheriff’s welcome to Dredge. What with everyone signing up for the frontlines, it’s hard to get good help around these parts—bandit gangs run amuck in the desert, and I’ll be damned if there aren’t more and more dangerous SIN hacks cropping up every day. That’s not to mention all of the nasty vermin here in Sertao, what with the ticks, the stridevipers, even those big old rinadons barreling through our caravans. I do what I can, but sometimes I think just one sheriff ain’t enough for this town. If you’re willing to bring some law to the lawless, you and I are gonna be good friends.

A little about Dredge: the city sits on the biggest crystite deposit on the continent, which keeps mining a booming business. If you ever need a few extra credits, just ask around for Cognac. His is the best mining operation in Sertao, and he’s always needing some heavy lifting. You might need that extra cash, seeing as that Accord-imposed Crystite Tax is coming into effect soon. Though I’m sure you know all about that already.

Looking forward to having you around.

-- Sheriff Nasseri", Unread = true, MailType = "mail", CreatedAt = 1406601100, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10027, Subject = "Greetings from Astrek Associations", SenderGuid = 2264, SenderName = "Astrek Associations", Body = @"Hello and welcome to the newly renovated, state-of-the-art Astrek Research Base, also known as Andreev Station. Astrek knows that pilots don’t care about playing it safe—that’s why we’re out here on the fringe of civilization, using these empty deserts to test our most explosive technology and perfect some truly lethal weaponry. We’re even sifting through the sands to salvage Chosen – that’s right, Chosen – technology so that we can turn their firepower right back on them.

ARES pilots visiting the area may be contacted by local Astrek executive Anton Hall with exciting opportunities to aid in our research endeavors. Our ARES volunteers have even reported coming face-to-face with Chosen Patrols while out on these assignments—so if you’re looking for excitement, look no further! We hope you’ll enjoy touring our facilities, and remember to try out our bleeding-edge battleframe technology, equipped with the offensive power to get you in and out of battle so fast you won’t have time to get injured. So why settle for less? Switch to Astrek today!

-- Astrek Associations", Unread = true, MailType = "mail", CreatedAt = 1406601200, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10028, Subject = "Welcome to The Nest", SenderGuid = 1613, SenderName = "Dr. Delacroix", Body = @"Good day, ARES 35, fancy seeing you at the Nest. I must say, your reputation precedes you. I’ve built up something of a reputation of myself, of course, as I’m sure the folks of Lab 16 would be quite livid to discover I’m still within hacking range of their facility. Not that I plan on relocating anytime soon—the SIN signal here is strong, and many critters avoid the Melding Wall, so I can do my network dabbling in peace.

But enough about me, I’m just so thrilled that fate has brought along such a strong, capable ARES pilot. You do help people, am I right? I’m afraid my only company out here thus far has been Ikinya and his stoic Blackhats gang, hardly dependable enough to be trusted with the things I deal with. If anything they’ve been quite a nuisance in the area, though I’ll tolerate them so long as they stay out of my hair. So what do you say, ARES 35? Ready to be my helping hand? Compensation included, of course. I’m no animal.

Regards,
Dr. Delacroix", Unread = true, MailType = "mail", CreatedAt = 1406601300, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10029, Subject = "Welcome to FOB Sagan", SenderGuid = 1636, SenderName = "Yuki Lin", Body = @"Welcome to FOB Sagan. While it must be strange to have a Kisuton executive welcoming you to an Accord base, I’ve been out here long enough to know a thing or two about the area. Living here isn’t for the faint of heart—Chosen attack this region regularly, to the point there was recently a full-scale evacuation of the nearby Orbital Communications Tower, following a particularly gruesome assault. It seems the Chosen were attempting to kidnap scientists in the chaos, as if attempting to gather intel. My associates have reported that there may even be a Chosen Commander in the area, which would explain the more organized nature of the recent attacks.

Although Kisuton’s artillery has been able to provide ample support to the Accord to fend off the Chosen, residents of FOB Sagan also have to deal with the aggressions of local gremlins. Don’t be fooled by their cute name, these are quite possibly the nastiest xeno-species transplant from Alpha Prime since hissers. Between them and the other hostile wildlife, I know FOB Sagan has plenty of need for experienced ARES pilots. Rest if you want, but when you’re ready to face the Chosen again, I’ll be waiting.

-- Yuki Lin", Unread = true, MailType = "mail", CreatedAt = 1406601400, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10030, Subject = "Welcome ARES 35", SenderGuid = 1006, SenderName = "Omnidyne-M Rep", Body = @"We here at Omnidyne-M would like to welcome all new ARES pilots to Lab 16, the most talked-about research facility in all of New Eden. Initially founded by Omnidyne scientist Dr. Mitra Bathsheba, the Lead Science Officer aboard the Arclight, Lab 16 was built with the sole intent of understanding the Melding, its creatures, and its impact on the world we now call home. Despite Dr. Bathsheba’s recent departure from our facility, we’re proud to report that her legacy is carried on by her esteemed protégé, Dr. Rina Joshi.

Due to the relative safety of our location – give or take the occasional Titanomoth – we rely less on Accord Guard personnel and more on the loyalty of ARES volunteers like yourself to protect our facilities and the top-secret projects maintained by our scientists. Be on the lookout for representatives of certain rival companies trying to gain access to internal information—while we wish to eventually share our findings with the citizens of New Eden, Omnidyne-M cannot condone premature disclosure of any Lab 16 projects at this time. After all, half-finished science is hardly science at all.

We thank you in advance for the time you commit to this facility. Omnidyne-M: the more we know, the safer you are.

-- Omnidyne-M HR", Unread = true, MailType = "mail", CreatedAt = 1406601500, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10031, Subject = "We could use you at Tecumseh Airbase", SenderGuid = 1689, SenderName = "Commander Kimbase", Body = @"35, the situation at Devil’s Tusk is getting out of hand, and Tecumseh Airbase is the last stop before the frontlines. Captain Fuller tells me you’re one of the best pilots to come out of the ARES program—if that’s true, you may be the help I need in training my troops. The raspers out here are nasty, but they ain’t nothing compared to what can crawl out of the magma on those islands. I’ll need your help to lead these maggots against the local Chosen and test out the new weapons we’ll be using to blow them out of the water.

Come see me when you’re ready, or go find Zed if you want a look at what’s to come. He’s a bit of a nut, but he’s the best scientist we got. The new equipment he’s been developing may be what gives us the edge in this war.

Stay sharp.

-- Commander Kimbase", Unread = true, MailType = "mail", CreatedAt = 1406601600, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10032, Subject = "Welcome to Hell", SenderGuid = 1052, SenderName = "Adm. Curtis Mokiao", Body = @"This is Admiral Mokiao of UASOCOM (United Accord Special Operations Command), addressing all new recruits to the Devil’s Tusk warfront. Welcome to Hell—what was once Omnidyne-M’s research paradise is now a fiery pit of Chosen and aggressive, over-evolved beasts. We got monsters like you’ve never seen before, from the firejacket, to scorchers (our resident hissers, but with the internal temperature of a lava pit) to the ash dragons, three times your size with breath to kill. Of course, you know you’re not out here for pest control: our prime target remains the Chosen units currently besieging our bases.

The Chosen out here are smarter and better organized than any we’ve previously encountered. They operate in patrols and appear to answer to a particular Chosen general: Serkan, whose elimination is your highest priority. Some have even put together death squads to stalk our more advanced pilots, so watch your back. Here’s what we need from you: dispose of the Delirium Engines the Chosen have been using to cause chaos in the wildlife – no doubt hoping to distract us while they gather intel – hunt down Serkan’s Field Commanders, and keep the Chosen out of our bases. And should you wander into a crossfire between the Chosen and our newest enemy, the Ophanim, do us a favor and help them kill each other. We don’t know much about the Ophanim, but we know enough to keep them away from our tech. FOB Harpoon is stocked with enough ammo to shoot up the moon, so don’t be bullet shy—help us knock the Chosen back to kingdom come. We’re depending on you, Pilot.

-- Admiral Mokiao", Unread = true, MailType = "mail", CreatedAt = 1406601700, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10033, Subject = "Here at the Crossroads", SenderGuid = 1857, SenderName = "Captain Wallach", Body = @"I wish I could give you good news, but Crossroads Station has more than just the Chosen to worry about. Firejackets, rockhorns, and those damn hell slingers are running wild and are apparently just as dangerous as your average Executioner; it’s been enough that we’ve had to dedicate special missions just to wiping out particularly aggressive wildlife.

I wish that was the worst of it, but it’s not. We’ve hardly had time to figure out what to call them and already the Ophanim are wreaking havoc on our facilities. Not only do they already have Arcfolding tech – bad enough – but Sergeant Rice and I keep finding their Arcfolding gates all over Accord facilities, including the base at Forest Watch, meaning they’re using that tech to spy on us. We’ve been sabotaging their gates as fast as we can; unfortunately, they’ve already managed to kidnap some of our troops. These pricks are becoming a major distraction to the war effort and I’m not going to tolerate their presence any longer than I have to. Help me deal with them and I’ll see you rewarded, assuming you’re up to the challenge.

-- Captain Wallach", Unread = true, MailType = "mail", CreatedAt = 1406601800, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10034, Subject = "Greetings from Kanaloa Research Station", SenderGuid = 1888, SenderName = "Commander Auttenberg", Body = @"Greetings from Kanaloa Research Station, the birthplace of Arcfolding and crystite weaponry alike. Our location unfortunately falls in the midst of numerous Chosen encampments, which heightens their threat to our facility. Reports of Chosen squads attacking our personnel are all too common, while the local SIN often falls victim to Strifebringer interference, leading to major communication problems. The Chosen are even brave enough to put down their own thumpers in the area, although they can be sabotaged and stripped for resources. With all this on our plate, I admit we’ve turned a blind eye to local black market trader Jack Voclain’s poaching excursions. While we cannot condone his dealings, his plans to thin out the local wildlife are the least of our concerns.

We are fortunate to have Sergeant Rask holding down the fort at Camp Jasper, but even they’re running low on resources. Any aid you can provide to her base will be greatly appreciated. The tide is turning, but we haven’t won the island yet.

-- Commander Auttenberg", Unread = true, MailType = "mail", CreatedAt = 1406601900, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 10035, Subject = "Welcome to the Stronghold", SenderGuid = 1889, SenderName = "Captain Park", Body = @"Welcome to the Stronghold, ARES 35. You’re standing in the oldest Accord Base on the island, established during the early days of the Centauri Company, the Accord partnership with Omnidyne-M that led to the discovery of Alpha Prime. It’s seen better days, but so far the facility has given us a firm foothold on the warfront. It seems Serkan has taken a particular interest in you—we could use that to our advantage. Serkan’s loyal have been a thorn in our side for too long now, and with some of them focused on your movements we may be able to reclaim the upper hand.

We’ve been monitoring Chosen activity as a whole and have compiled a list of Chosen Targets of Interest to be eradicated; if you’re as adept as they say, we’ll have no trouble eliminating them. There are also a number of personnel missing from the facility, and the number has only gone up in recent days; whether they’ve been taken by Chosen or the Ophanim has yet to be determined. I hope you’re beginning to feel the weight of this war, 35, because it’s only just begun.

-- Captain Park", Unread = true, MailType = "mail", CreatedAt = 1406602000, AttachmentCount = 0, Attachments = Array.Empty<MailAttachments>() },
            new() { Id = 373321, Subject = "It's been a crazy day - Free gifts inside", SenderGuid = 0, SenderName = "Red 5 Studios", Body = @"Hello,

Last night we released a new patch to Firefall that provided many new updates to the game including; more content, the first story campaign missions, new progression changes, and more. As part of this update, the way gear and equipment is calculated changed requiring us to mark your old gear as un-equippable. We provided temporary gear that would be appropriate for your battleframes, but this gear had constraint values that were scaled too high for the quality of the equipment making it difficult to equip your battleframes.

The Accord are delivering new crates of equipment to you and should be available via the Calldown section of your inventory. If you are tier 3 or 4, this new gear crate will have two sets of equipment at different qualities so that you can mix and match.

We also realize that many of you have spent large amounts of time and resources to craft the gear that is now obsolete. As our way of saying thank you for your understanding and patience with these changes during our Beta process, we've attached a few rewards to this message. These include:

   - A 7-day VIP package giving you access to crystite bonuses, additional Marketplace slots, and more Workbenches for crafting.

   - A stack of 5 1-hour 20% resource boosts that you can apply to rebuild your stockpiles.

The attached items will appear in your inventory after clicking the Redeem All button below.

You are important to us and we want to thank you for participating in the Firefall Beta and your patience while we work towards making Firefall the best game it can be.

Sincerely,

The Red 5 Tribe", Unread = true, MailType = "mail", CreatedAt = 1391247422, AttachmentCount = 6, Attachments = new MailAttachments[] { new() { ItemSdbId = 86360, ItemId = null, Quantity = 1, Claimed = false }, new() { ItemSdbId = 81361, ItemId = 9160962539553639933, Quantity = 1, Claimed = false }, new() { ItemSdbId = 81361, ItemId = 9157318587727971069, Quantity = 1, Claimed = false }, new() { ItemSdbId = 81361, ItemId = 9177587098021734397, Quantity = 1, Claimed = false }, new() { ItemSdbId = 81361, ItemId = 9168393176584511997, Quantity = 1, Claimed = false }, new() { ItemSdbId = 81361, ItemId = 9164439237885112061, Quantity = 1, Claimed = false } } },
            new() { Id = 3453221, Subject = "Happy Valentine's Day!", SenderGuid = 0, SenderName = "Red 5 Studios", Body = @"Happy Valentine's Day!

Thank you for joining us in New Eden, today! Please accept this gift of 5 candy heart consumables. You can use them to ""show the love"" to other players, giving them a 1 hour boost to XP.

With Love,
The Firefall Dev Team
", Unread = false, MailType = "mail", CreatedAt = 1392395174, AttachmentCount = 1, Attachments = new MailAttachments[] { new() { ItemSdbId = 85824, ItemId = null, Quantity = 5, Claimed = false } } }
        };
    }
}

public class BatchMailReq
{
    public List<string>? MessageIds { get; set; }
}

public class MailCheckReq
{
    public string? Recipient { get; set; }
    public ulong? RecipientGuid { get; set; }
}
