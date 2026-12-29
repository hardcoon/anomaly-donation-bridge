-- Exercise the real descriptors and registry against a deterministic, isolated ALife model.
local core,optional=assert(arg[1]),assert(arg[3])
local function module(path,name)
    local env=setmetatable({},{__index=_G})
    _G[name]=env
    setfenv(assert(loadfile(path.."/"..name..".script")),env)()
    return env
end
math.randomseed(17)
local clock,ms,war=0,0,true
local events,news,save,objects={}, {}, {}, {}
function printf(f,...) error(string.format(f,...)) end
function RegisterScriptCallback(k,fn) assert(not events[k]);events[k]=fn end
function IsWarfare() return war end
function get_actor_true_community() return "stalker" end
function time_global() return ms end
function alife_object(id) return objects[id] end
function get_object_story_id(id) return objects[id] and objects[id].story end
function IsStalker(_,cls) return cls=="stalker" end
local function yes() return true end
local function no() return false end
local function identity(v) return v end
local function levelid() return 1 end
local function pos(n) return {x=n,z=0} end
function game_graph() return {vertex=function(_,l) return {level_id=function() return l end} end} end
function save_var() end
game={translate_string=identity,get_game_time=function()
    return {diffSec=function(_,t) return clock-t.clock end}
end}
utils_data={CTime_from_table=identity,CTime_to_table=function()
    return {Y=2024,M=2,D=28,h=23,m=45,s=0,clock=clock}
end}
alife_storage_manager={get_state=function() return save end}
db={actor={alive=yes,position=function() return pos(0) end,game_vertex_id=levelid}}
level={name=function() return "k00_marsh" end,object_by_id=function(id)
    return objects[id] and objects[id].client
end}
axr_companions={companion_squads={}}
local rel={}
local sides={"stalker","bandit","dolg"}
local function get(a,b) return rel[a..b] or -1234 end
local function set(a,b,v) rel[a..b]=v end
game_relations={factions_table=sides,FRIENDS=1000,ENEMIES=-1000,get_factions_community=get,
    set_factions_community_num=set,save_relation=function(a,b,v) set(a,b,v);set(b,a,v) end,
    is_factions_enemies=function(a,b) return get(a,b)<=-1000 end}
local purges,aggression,regrowth=0,0,0
warfare={initialized=true,ignore={},actor_faction="stalker",registered_squads={},snap=function() purges=purges+1 end}
warfare_factions={factions=sides,faction_information={},update_faction=function(f)
    local o=warfare_options.options.factions[f]
    if o.participate_in_warfare or o.random_patrols then regrowth=regrowth+1 end
end}
warfare_options={options={factions={}}}
for _,f in ipairs(sides) do
    warfare.registered_squads[f]={}
    warfare_options.options.factions[f]={expansion_aggression=25,participate_in_warfare=true,random_patrols=true}
    warfare_factions.faction_information[f]={base_count=1}
end
game_statistics={actor_statistics={emissions={count=0}}}
local surge={started=false,condlist={},get_nearest_cover=levelid}
surge_manager={get_surge_manager=function() return surge end,start_surge=function() surge.started=true end,
    is_started=function() return surge.started end}
level_weathers={valid_levels={k00_marsh=true}}
ui_options={get=yes}
has_alife_info=no
xr_logic={pick_section_from_condlist=function() return "true" end}
SIMBOARD={squads={},smarts={},smarts_by_names={}}
local function smart(id,f,kind)
    local sm={id=id,name=function() return "pos"..id end,position=pos(id),m_game_vertex_id=1,
        owning_faction=f,props={[kind]=1},max_population=8,defense_count=6}
    objects[id]=sm;SIMBOARD.smarts_by_names[sm:name()]=sm;SIMBOARD.smarts[id]={squads={}}
    return sm
end
local house=smart(10,"stalker","base")
local other=smart(20,"bandit","base")
local city=smart(30,"dolg","base")
local point=smart(40,"none","resource")
smart_terrain_warfare={random_patrols={},invasions={},patrol_squads={},smart_owners={},
    process_targets=function(sm) aggression=warfare_options.options.factions[sm.owning_faction].expansion_aggression end,
    check_owner=function(sm)
        for id in pairs(SIMBOARD.smarts[sm.id].squads) do
            local q=objects[id]
            if q and q.current_action==1 and warfare.registered_squads[q.player_id][id] then sm.owning_faction=q.player_id end
        end
    end}
sim_squad_warfare={set_target=function(q,id)
    q.current_target_id=id;q.current_action=0;warfare.registered_squads[q.player_id][q.id]=id
end,remove_squad=function(q) warfare.registered_squads[q.player_id][q.id]=nil end,
    squad_warfare_update=function(q) q.current_action=1 end}
faction_expansions={get_spawn_section=identity,get_faction_squad=identity}
anomaly_donation_bridge_catalog={is_available=yes}
ini_sys={section_exist=yes,r_string_ex=function(_,s) return s end,r_bool_ex=yes}
local serial=100
local function alloc() serial=serial+1;return serial end
local function name(self) return "sim_"..self.id end
local function spawn(sm,f,n)
    local q={id=alloc(),player_id=f,position=sm.position,common=true,current_action=1,current_target_id=sm.id,
        smart_id=sm.id,m_game_vertex_id=1,units={},name=name,section_name=name,
        get_squad_community=function(self) return self.player_id end,
        npc_count=function(self) return #self.units end,
        squad_members=function(self) local i=0;return function() i=i+1;return self.units[i] end end}
    objects[q.id]=q;SIMBOARD.squads[q.id]=true;SIMBOARD.smarts[sm.id].squads[q.id]=true
    warfare.registered_squads[f][q.id]=sm.id
    for i=1,n do
        local u={id=alloc(),group_id=q.id,name=name,section_name=name,clsid=function() return "stalker" end,alive=yes}
        function u:kill() error("server kill bypasses se_stalker:on_death") end
        function u:on_death()
            self.alive=no
            for k,v in ipairs(q.units) do if v==self then table.remove(q.units,k);break end end
            if #q.units==0 then
                SIMBOARD.smarts[sm.id].squads[q.id]=nil;SIMBOARD.squads[q.id]=nil
                -- safe_release_manager only releases a server squad on a later update.
                if not sim_offline_combat then sim_squad_warfare.remove_squad(q);objects[q.id]=nil end
            end
        end
        q.units[i]=u;objects[u.id]=u
    end
    return q
end
function SIMBOARD:create_squad(sm,f) return spawn(sm,f,2) end
local prefix="anomaly_donation_bridge_"
local common=module(core,prefix.."common")
-- Read what the PDA receives, including any substitutions made by the game codec.
news_manager={send_tip=function(_,bytes)
    news[#news+1]=common.game_text_utf8(bytes) or "?"
end}
module(core,prefix.."relife_companions")
local reg=module(core,prefix.."registry")
reg.safe_zone_check=function() return nil end
module(core,prefix.."warfare_world")
module(core,prefix.."warfare_politics")
module(core,prefix.."warfare")
for _,id in ipairs({"wf_reinforce_self","wf_reinforce","wf_strategy","wf_capture","wf_defect","shuffle_relations","wf_loss_self","wf_loss","wf_collapse","wf_contract","great_emission","wf_assault","wf_leader"}) do
    module(optional,prefix.."effect_hardcoon_adb_"..id).on_game_start()
    assert(reg.get("hardcoon.adb."..id))
end
local function advance(n)
    local before=#news
    for i=1,n or 15 do ms=ms+100;reg.update(ms) end
    for i=before+1,#news do
        assert(not (news[i]:find("?",1,true) or news[i]:find("—",1,true) or news[i]:find("–",1,true)),news[i])
    end
end
local function run(id,p,expected,key,donation)
    local c={command_id=key or tostring(alloc()),donation_id=donation or tostring(alloc())}
    local status,info=reg.dispatch("hardcoon.adb."..id,{actor=db.actor,command=c},p or {})
    assert(status==(expected or "executed"),id.." returned "..status.."/"..info)
    return info
end
local function state() return save.adb_warfare_v1 end
local function copy(t)
    if type(t)~="table" then assert(type(t)~="userdata" and type(t)~="function");return t end
    local out={}
    for k,v in pairs(t) do out[k]=copy(v) end
    return out
end
local function reload() save=copy(save);reg.on_game_load();advance(1) end

local batchOpen=true
anomaly_donation_bridge_runtime={batch_pending=function() return batchOpen end}
run("wf_strategy",{factions="dolg",mode="defend"},nil,nil,"same_donation")
advance();assert(#news==0)
run("wf_strategy",{factions="dolg",mode="restore"},nil,nil,"same_donation")
batchOpen=false
advance()
assert(#news==1 and news[1]=="«Долг» переходит к обороне до 29.02.2024 в 23:45.\n«Долг» снова действует самостоятельно.",news[1])
war=false
run("wf_contract",{},"rejected")
run("shuffle_relations",{factions="bandit"},"rejected")
run("shuffle_relations",{reset_diplomacy="true"},"rejected")
set("bandit","stalker",-1765)
run("shuffle_relations",{factions="bandit,stalker"})
assert(get("bandit","stalker")>=0 and get("dolg","bandit")==-1234)
local token="manual:diplomacy-reset:"..string.rep("a",32)
run("shuffle_relations",{reset_diplomacy="true"},nil,nil,token)
assert(get("bandit","stalker")==-1765 and get("stalker","bandit")==-1234)
war=true
reload()
run("wf_contract",{mode="peace",hours="2"})
advance()
assert(news[#news]=="Всеобщее перемирие до 29.02.2024 в 01:45." and get("bandit","stalker")==0,news[#news])
run("wf_contract",{mode="war",hours="1"})
run("shuffle_relations",{factions="bandit,stalker",contract="after"})
reload()
assert(get("bandit","stalker")==-2000)
clock=3601;advance()
assert(get("bandit","stalker")==0)
clock=7201;advance()
assert(news[#news]=="Перемирие закончилось.",news[#news])
assert(get("bandit","stalker")>=0)
run("wf_contract",{mode="against"})
assert(get("bandit","dolg")>0 and get("stalker","bandit")<0)
run("shuffle_relations",{factions="bandit,dolg",contract="cancel"})
assert(#state().contracts==0)
run("shuffle_relations",{reset_diplomacy="true"},nil,nil,token)
assert(get("bandit","stalker")==-1765)
run("wf_strategy",{factions="bandit",mode="defend",hours="1"})
smart_terrain_warfare.process_targets(other);assert(aggression==0)
clock=11000;advance()
smart_terrain_warfare.process_targets(other);assert(aggression==25)
run("wf_strategy",{factions="bandit",mode="expand"})
smart_terrain_warfare.process_targets(other)
assert(aggression==100 and warfare_options.options.factions.bandit.expansion_aggression==25)
run("wf_strategy",{factions="bandit",mode="restore"})
assert(not state().strategies.bandit)

-- Skip and actual end both emit emission_end, in opposite order relative to started=false.
local mixed=spawn(house,"stalker",3)
mixed.units[2].story="important"
local first=spawn(house,"stalker",4)
local second=spawn(other,"bandit",8)
run("great_emission",{percent="4"},"rejected")
run("great_emission")
surge.started=false;events.actor_on_interaction("anomalies",nil,"emission_end")
advance(60)
assert(#first.units==4 and not state().surge)
run("great_emission")
reload()
game_statistics.actor_statistics.emissions.count=1
events.actor_on_interaction("anomalies",nil,"emission_end")
surge.started=false
advance(65)
warfare.snap();assert(purges==0)
warfare.snap();assert(purges==1)
assert(#mixed.units==3 and #first.units==3 and #second.units==6)
war=false
run("great_emission",{percent="100"})
events.actor_on_interaction("anomalies",nil,"emission_end")
surge.started=false
advance(65)
assert(#mixed.units==3 and #first.units==0 and #second.units==0)
war=true
reload()
run("wf_reinforce_self",{count="2"},"executed","once")
advance(1);reload();advance()
assert(run("wf_reinforce_self",{},"executed","once")=="warfare_already_applied")
local function count(f)
    local n=0
    for _ in pairs(warfare.registered_squads[f]) do n=n+1 end
    return n
end
assert(count("stalker")==3 and not state().job)
run("wf_reinforce",{factions="bandit",tasks="expand",ranks="novice"})
advance();assert(count("bandit")==1)
run("wf_loss_self",{count="2"});advance();assert(count("stalker")==1 and #mixed.units==3)
run("wf_loss",{factions="bandit"});advance();assert(count("bandit")==0)
run("wf_capture",{factions="dolg"});advance();assert(point.owning_faction=="dolg")
-- Never destroy a garrison if the replacement has been excluded or the point is protected.
anomaly_donation_bridge_catalog.is_available=no
run("wf_capture",{factions="bandit"},"deferred")
anomaly_donation_bridge_catalog.is_available=yes
local guard=objects[next(warfare.registered_squads.dolg)]
guard.units[1].story="story"
run("wf_capture",{factions="bandit"},"deferred")
assert(point.owning_faction=="dolg" and #guard.units==2)
guard.units[1].story=nil
run("wf_capture",{factions="bandit"});advance();assert(point.owning_faction=="bandit")
local defector=spawn(city,"dolg",2)
local man=defector.units[1]
man.client={alive=yes,side="dolg",character_community=function(self) return self.side end,
    set_character_community=function(self,f) self.side=f end}
run("wf_defect",{factions="dolg",destination="chosen",recipients="stalker",units="percent",percent="100"})
advance();assert(defector.player_id=="stalker" and man.client.side=="stalker" and not warfare.registered_squads.dolg[defector.id])
defector.player_id="dolg";man.client.side="dolg";reload()
assert(defector.player_id=="stalker" and man.client.side=="stalker" and defector.units[1]==man)
local incoming=spawn(other,"bandit",3)
run("wf_assault");advance()
assert(incoming.current_target_id==house.id)
run("wf_contract",{mode="peace",hours="1"});advance();assert(incoming.current_target_id==other.id)
clock=clock+3601;advance();assert(incoming.current_target_id==house.id)
clock=clock+7201;advance();assert(not state().assault and incoming.current_target_id==other.id)
run("wf_leader");advance()
assert(count("bandit")==1)
run("wf_collapse",{mode="exclude",factions="bandit"});advance()
assert(count("bandit")==0 and other.owning_faction=="none")
reload()
warfare_factions.update_faction("bandit")
assert(regrowth==0 and warfare_options.options.factions.bandit.participate_in_warfare)
run("wf_reinforce",{factions="bandit"},"deferred")
local old=save
save={};reg.on_game_load();advance()
warfare_factions.update_faction("bandit");assert(regrowth==1)
run("shuffle_relations",{reset_diplomacy="true"},"rejected",nil,token)
save=old;reload()
run("wf_collapse",{mode="reset",factions="stalker"});advance()
assert(not state().blocked.stalker and #mixed.units==3)
print("Warfare: 13 descriptors, guards, squads, strategies, diplomacy, save isolation and emission passed")

-- Multiple sides are planned once. A reload must not roll a second target or
-- repeat the first squad. The donation still produces one PDA summary.
local trio="stalker,bandit,dolg"
local function resetWorld()
    save,objects,news,rel={},{},{},{}
    SIMBOARD.squads={};SIMBOARD.smarts={};SIMBOARD.smarts_by_names={}
    for _,f in ipairs(sides) do warfare.registered_squads[f]={} end
    house=smart(10,"stalker","base")
    other=smart(20,"bandit","base")
    city=smart(30,"dolg","base")
    reg.on_game_load();advance()
end
resetWorld()
run("wf_collapse",{factions=trio,faction_mode="invalid"},"rejected")
run("wf_reinforce",{factions=trio,faction_mode="all",count="2"},nil,"all_once")
advance(1);reload();advance(25)
assert(count("stalker")==2 and count("bandit")==2 and count("dolg")==2 and #news==1)
assert(run("wf_reinforce",{factions=trio,faction_mode="all"},"executed","all_once")=="warfare_already_applied")
run("wf_loss",{factions=trio,faction_mode="all",count="1"})
advance(20)
assert(count("stalker")==1 and count("bandit")==1 and count("dolg")==1 and #news==2)
assert(select(2,news[2]:gsub("\n",""))==2 and news[2]:find("«Долг» потерял 1 отряд.",1,true)
    and news[2]:find("Бандиты потеряли 1 отряд.",1,true),news[2])
run("wf_strategy",{factions=trio,faction_mode="all",mode="defend",hours="1"})
reload()
for _,f in ipairs(sides) do assert(state().strategies[f].mode=="defend") end
run("wf_strategy",{factions=trio,faction_mode="all",mode="restore"})
assert(not next(state().strategies))
run("wf_strategy",{factions=trio,mode="expand"})
local side=next(state().strategies)
assert(side and not next(state().strategies,side))
run("wf_collapse",{factions=trio,mode="exclude",skip_actor="true",faction_mode="all"})
advance(1);reload();advance(20)
assert(not state().blocked.stalker and state().blocked.bandit and state().blocked.dolg)
assert(count("stalker")==1 and count("bandit")==0 and count("dolg")==0)

resetWorld()
run("wf_collapse",{factions=trio,mode="exclude",faction_mode="all"},nil,"three")
advance(1);reload();advance()
assert(state().blocked.stalker and state().blocked.bandit and state().blocked.dolg and #news==1)
resetWorld()
run("wf_collapse",{factions=trio,mode="exclude"})
advance()
local chosen=next(state().blocked)
assert(chosen and not next(state().blocked,chosen))
resetWorld()
local resources={smart(41,"none","resource"),smart(42,"none","resource"),smart(43,"none","resource")}
run("wf_capture",{factions=trio,faction_mode="all",count="2"})
advance(1);reload();advance(25)
local owners={}
for _,sm in ipairs(resources) do owners[sm.owning_faction]=true end
assert(owners.stalker and owners.bandit and owners.dolg and #news==1)
resetWorld()
run("shuffle_relations",{factions=trio,faction_mode="random"})
local changed=0
for _,pair in ipairs({{"stalker","bandit"},{"stalker","dolg"},{"bandit","dolg"}}) do
    if get(pair[1],pair[2])~=-1234 then changed=changed+1 end
end
assert(changed==1)
advance()
assert(news[1]:find("Изменены отношения между ",1,true) and news[1]:find(" и ",1,true),news[1])
resetWorld()
run("shuffle_relations",{factions=trio})
advance()
assert(news[1]=="Изменены отношения между 3 группировками.",news[1])
assert(get("stalker","bandit")~=-1234 and get("stalker","dolg")~=-1234 and get("bandit","dolg")~=-1234)

-- Three sources and two recipients, then two sources and three recipients.
-- No self-transfers, repeated recipients or second transfer of an arriving squad.
for _,case in ipairs({{trio,"bandit,dolg",2},{"bandit,dolg",trio,2},{trio,trio,3},
    {trio,trio,1,"random"},{trio,"stalker",1}}) do
    resetWorld()
    local squads={stalker=spawn(house,"stalker",2),bandit=spawn(other,"bandit",2),dolg=spawn(city,"dolg",2)}
    run("wf_defect",{factions=case[1],destination="chosen",recipients=case[2],faction_mode=case[4] or "all",
        units="percent",percent="100"})
    advance(1);reload();advance(25)
    local targets,n={},0
    for f,q in pairs(squads) do
        if q.player_id~=f then
            assert(case[1]:find(f,1,true) and case[2]:find(q.player_id,1,true) and not targets[q.player_id])
            targets[q.player_id]=true;n=n+1
        end
    end
    assert(n==case[3] and #news==1)
end
resetWorld()
spawn(house,"stalker",2)
run("wf_defect",{factions="stalker",destination="chosen",recipients="stalker",faction_mode="all"},"deferred")
print("Warfare faction modes: random/all, 1:1 transfers, unique capture points and resume passed")

-- An empty squad can wait for safe_release_manager while a rival still has
-- its ID and cached power. Reproduce the OCS lookup between these ticks.
do
    resetWorld()
    local victim=spawn(house,"stalker",2)
    local enemy=spawn(other,"bandit",1)
    local id,rival=victim.id,enemy.id
    local removals=0
    sim_offline_combat={ocs_power={[id]=1200,[rival]=500},opponents={[id]=rival,[rival]=id},
        squads_by_level={[1]={[id]=true,[rival]=true}},
        remove_squad_info=function(sq,sid,_,lid)
            assert(sq==victim and sid==id and lid==1 and #sq.units==0)
            removals=removals+1
            sim_offline_combat.squads_by_level[lid][sid]=nil
            sim_squad_warfare.remove_squad(sq)
        end}
    run("wf_loss_self",{count="1"})
    advance()
    assert(removals==1 and not SIMBOARD.squads[id] and not warfare.registered_squads.stalker[id])
    assert(not next(sim_offline_combat.opponents) and not sim_offline_combat.ocs_power[id])
    assert(sim_offline_combat.ocs_power[rival]==500 and sim_offline_combat.squads_by_level[1][rival])
    sim_offline_combat=nil
end

-- Exercise all non-checkbox modes with each individual checkbox choice.
-- Numeric inputs use boundary and representative interior values.
local counts={}
local function scenario(id)
    resetWorld()
    smart_terrain_warfare.random_patrols={}
    smart_terrain_warfare.patrol_squads={}
    counts[id]=(counts[id] or 0)+1
end
local function checked()
    advance(1);reload();advance(35)
    assert(not state().job and #news==1, "unfinished operation or duplicate summary")
end
local modes={"random","all"}
local points={"base","territory","resource"}
local scopes={"nearest","local","random"}
local two="bandit,dolg"
local function opts(id,mode)
    if id:find("_self") then return {},1 end
    return {factions=two,faction_mode=mode},mode=="all" and 2 or 1
end
local function byScope(id,fn)
    for _,mode in ipairs(id:find("_self") and {"self"} or modes) do
        for _,scope in ipairs(scopes) do
            local p,n=opts(id,mode)
            p.scope=scope
            fn(p,n)
        end
    end
end
for _,id in ipairs({"wf_reinforce_self","wf_reinforce"}) do
    byScope(id,function(p,n)
        for _,rank in ipairs({"auto","novice","advanced","veteran"}) do
        for _,task in ipairs({"auto","defend","expand","patrol"}) do
        for _,where in ipairs(points) do
        for _,amount in ipairs({"1","2","999"}) do
            scenario(id)
            smart(46,"none","territory")
            for k,f in ipairs(sides) do
                local start=smart(50+k,f,where)
                start.max_population=2
                smart(70+k,f,where=="resource" and "territory" or "resource")
                objects[k*10].max_population=0
            end
            p.places=where;p.ranks=rank;p.tasks=task;p.count=amount
            run(id,p);checked()
            local total=0
            for k,f in ipairs(sides) do
                local own=0
                for sid,dest in pairs(warfare.registered_squads[f]) do
                    local q=objects[sid]
                    assert(q.smart_id==50+k and q.current_target_id==dest)
                    if task=="expand" then assert(objects[dest].owning_faction~=f)
                    elseif task=="patrol" then assert(dest~=q.smart_id and objects[dest].owning_faction==f and smart_terrain_warfare.random_patrols[sid]==f)
                    else assert(dest==q.smart_id) end
                    own=own+1
                end
                if own>0 then
                    assert(own==math.min(2,tonumber(amount)) and ((f=="stalker")== (not p.factions)))
                    total=total+1
                end
            end
            assert(total==n)
        end end end end
    end)
end
for _,id in ipairs({"wf_loss","wf_loss_self"}) do
    byScope(id,function(p,n)
        for _,all in ipairs({"true","false"}) do
        for _,where in ipairs(all=="true" and points or {"base","resource","territory","road","patrol"}) do
        for _,amount in ipairs(all=="true" and {"1"} or {"1","2","999"}) do
            scenario(id)
            local online=0
            for k,f in ipairs(sides) do
                local start=smart(50+k,f,where=="road" and "base" or where)
                for i=1,3 do
                    local q=spawn(start,f,2)
                    if where=="road" then q.current_action=0 end
                    if where=="patrol" then smart_terrain_warfare.random_patrols[q.id]=f end
                    local u=q.units[1];u.online=true
                    u.client={alive=yes,kill=function() online=online+1;u:on_death() end}
                end
            end
            p.places=where;p.garrison=all;p.count=amount
            run(id,p);checked()
            local removed=n*(all=="true" and 3 or math.min(3,tonumber(amount)))
            assert(online==removed and count("bandit")+count("dolg")+count("stalker")==9-removed)
        end end end
    end)
end

for _,mode in ipairs(modes) do
    for _,kind in ipairs(points) do
    for _,hostile in ipairs({true,false}) do
    for _,amount in ipairs({"1","2","999"}) do
        scenario("wf_capture")
        local spots={}
        for i=1,4 do
            local sm=smart(i,hostile and "stalker" or "none",kind)
            if hostile then spawn(sm,"stalker",2) end
            spots[i]=sm
        end
        run("wf_capture",{factions=two,faction_mode=mode,places=kind,count=amount});checked()
        local taken,owners=0,{}
        for _,sm in ipairs(spots) do
            local f=sm.owning_faction
            if f=="bandit" or f=="dolg" then taken=taken+1;owners[f]=true end
        end
        local n=mode=="all" and 2 or 1
        assert(taken==math.min(4,n*tonumber(amount)))
        if mode=="all" then assert(owners.bandit and owners.dolg) end
    end end end

    for _,to in ipairs({"chosen","other","actor","enemy"}) do
    for _,size in ipairs({{"count","1",1},{"count","999",4},{"percent","1",1},{"percent","50",2},{"percent","100",4}}) do
        scenario("wf_defect")
        local squads={}
        for _,f in ipairs({"bandit","dolg"}) do
            for i=1,4 do squads[#squads+1]={f,spawn(f=="bandit" and other or city,f,2)} end
        end
        local p={factions=two,faction_mode=mode,destination=to,recipients="stalker,bandit",units=size[1]}
        p[size[1]]=size[2]
        run("wf_defect",p);checked()
        local recipients,moved={},0
        for _,r in ipairs(squads) do
            local src,q=r[1],r[2]
            if q.player_id~=src then
                local dst=q.player_id
                assert(not recipients[dst] or recipients[dst]==src)
                if to=="actor" then assert(dst=="stalker") end
                if to=="chosen" then assert(dst~="dolg") end
                assert(warfare.registered_squads[dst][q.id] and not warfare.registered_squads[src][q.id])
                moved=moved+1;recipients[dst]=src
            end
        end
        assert(moved==size[3]*(mode=="all" and to~="actor" and 2 or 1))
    end end
    for _,skip in ipairs({"false","true"}) do
    for _,action in ipairs({"reset","exclude"}) do
        scenario("wf_collapse")
        for _,s in ipairs({house,other,city}) do spawn(s,s.owning_faction,3) end
        run("wf_collapse",{factions=trio,faction_mode=mode,mode=action,skip_actor=skip});checked()
        local blocked,total=0,0
        for _,f in ipairs(sides) do
            blocked=blocked+(state().blocked[f] and 1 or 0)
            total=total+count(f)
        end
        local n=mode=="all" and (skip=="true" and 2 or 3) or 1
        assert(total==3-n and blocked==(action=="exclude" and n or 0))
        if skip=="true" then assert(count("stalker")==1) end
    end end
    for _,action in ipairs({"defend","expand","restore"}) do
    for _,h in ipairs(action=="restore" and {"1"} or {"1","24","900"}) do
        scenario("wf_strategy")
        local p={factions=two,faction_mode=mode,mode=action,hours=h}
        if action=="restore" then run("wf_strategy",{factions=two,faction_mode="all",mode="defend"});advance();news={} end
        run("wf_strategy",p);checked()
        local n=0
        for _,v in pairs(state().strategies) do
            n=n+1
            if action~="restore" then assert(v.mode==action and v.timer.seconds==3600*tonumber(h)) end
        end
        local wanted=mode=="all" and 2 or 1
        assert(n==(action=="restore" and 2-wanted or wanted))
        clock=clock+901*3600;advance()
        assert(not next(state().strategies))
    end end
end

for _,contract in ipairs({"peace","war","against"}) do
for _,h in ipairs({"1","24","900"}) do
for _,mode in ipairs(modes) do
for _,policy in ipairs({"after","cancel","reset","expire"}) do
    scenario("wf_contract")
    run("wf_contract",{mode=contract,hours=h});checked()
    local relation=get("bandit","dolg")
    assert(relation==({peace=0,war=-2000,against=2000})[contract])
    assert(get("stalker","bandit")== (contract=="peace" and 0 or -2000))
    assert(state().contracts[1].timer.seconds==tonumber(h)*3600)
    if policy=="after" or policy=="cancel" then
        counts.shuffle_relations=(counts.shuffle_relations or 0)+1
        run("shuffle_relations",{factions=trio,faction_mode=mode,contract=policy})
        reload()
        if policy=="after" then
            assert(get("bandit","dolg")==relation and #state().contracts==1)
        else assert(#state().contracts==0) end
    elseif policy=="reset" then
        run("shuffle_relations",{reset_diplomacy="true"},nil,nil,token)
        assert(not state().base and #state().contracts==0)
    end
    clock=clock+tonumber(h)*3600+1;advance()
    assert(#state().contracts==0 and not state().base)
    local changed=0
    for _,pair in ipairs({{"stalker","bandit"},{"stalker","dolg"},{"bandit","dolg"}}) do
        if get(pair[1],pair[2])~=-1234 then changed=changed+1 end
    end
    assert(changed==((policy=="after" or policy=="cancel") and (mode=="all" and 3 or 1) or 0))
end end end end

for _,h in ipairs({"1","3","900"}) do
    scenario("wf_assault")
    local sq=spawn(other,"bandit",1)
    run("wf_assault",{hours=h});checked()
    assert(sq.current_target_id==house.id)
    clock=clock+tonumber(h)*3600+1;advance()
    assert(not state().assault and sq.current_target_id==other.id)
end

for _,pct in ipairs({5,25,50,100}) do
    scenario("wf_leader")
    for i=1,20 do spawn(house,"stalker",1) end
    spawn(other,"bandit",1)
    run("wf_leader",{percent=tostring(pct)});checked()
    assert(count("stalker")==20-math.ceil(20*pct/100) and count("bandit")==1)
    for _,warMode in ipairs({true,false}) do
        for _,skip in ipairs({true,false}) do
            scenario("great_emission")
            war=warMode
            local a,b,c=spawn(house,"stalker",20),spawn(other,"bandit",11),spawn(city,"dolg",4)
            c.units[1].story="story"
            run("great_emission",{percent=tostring(pct)})
            run("great_emission",{},"deferred")
            reload()
            if skip then surge.started=false end
            events.actor_on_interaction("anomalies",nil,"emission_end")
            surge.started=false
            advance(49);reload();advance(85)
            assert(not state().job and not state().surge and #c.units==4)
            assert(#a.units==20-(skip and 0 or math.floor(20*pct/100+0.5)))
            assert(#b.units==11-(skip and 0 or math.floor(11*pct/100+0.5)))
            war=true
        end
    end
end
-- Base and resource are alternatives in a single nearest-first search.
-- A full point is not a candidate. Single-point losses leave other points alone.
do
    for _,suffix in ipairs({"","_self"}) do
        resetWorld()
        local near=smart(5,"stalker","resource")
        near.max_population=3
        local params={places="base,resource",scope="nearest",count="3"}
        if suffix=="" then params.factions="stalker" end
        run("wf_reinforce"..suffix,params);advance()
        assert(count("stalker")==3)
        for id in pairs(warfare.registered_squads.stalker) do assert(objects[id].smart_id==near.id) end
        params.count="2"
        run("wf_reinforce"..suffix,params);advance()
        assert(count("stalker")==5)
        params.count="999";params.garrison="true"
        -- Target assignment means travelling until Warfare confirms arrival.
        run("wf_loss"..suffix,params,"deferred")
        for id in pairs(warfare.registered_squads.stalker) do
            sim_squad_warfare.squad_warfare_update(objects[id])
        end
        run("wf_loss"..suffix,params);advance(20)
        assert(count("stalker")==2)
        for id in pairs(warfare.registered_squads.stalker) do assert(objects[id].smart_id==house.id) end
        local protected=spawn(house,"stalker",2)
        protected.units[1].story="story"
        params.garrison="false"
        run("wf_loss"..suffix,params);advance(20)
        assert(count("stalker")==1 and #protected.units==2)
        run("wf_loss"..suffix,params,"deferred")
    end
    print("Warfare: nearest eligible point, 999 limit, protected squads and single point losses passed")
end

-- Exercise finished jobs without requiring hundreds of live test squads.
do
    resetWorld()
    local function expect(job,text)
        job.index=1;job.rows={}
        state().job=job
        advance()
        assert(news[#news]==text,news[#news])
    end
    game_relations.factions_table={"stalker","bandit","dolg","freedom","army","csky"}
    run("shuffle_relations",{factions="dolg,freedom"})
    advance()
    assert(news[1]=="Изменены отношения между «Долгом» и «Свободой».",news[1])
    run("shuffle_relations",{factions=table.concat(game_relations.factions_table,",")})
    advance()
    assert(news[2]=="Изменены отношения между 6 группировками.",news[2])
    game_relations.factions_table=sides
    expect({kind="wf_defect",f="army",to="dolg",done=1},"1 отряд военных перешёл к «Долгу».")
    expect({kind="wf_defect",f="dolg",to="freedom",done=2},"2 отряда «Долга» перешли к «Свободе».")
    expect({kind="wf_reinforce",f="dolg",point="Старый хутор",task="defend",done=2},
        "На точку «Старый хутор» прибыли 2 отряда «Долга» для обороны.")
    expect({kind="wf_reinforce",f="dolg",point="Старый хутор",task="defend",mixedPoints=true,mixedTasks=true,done=2},
        "2 отряда «Долга» прибыли.")
    expect({kind="wf_capture",f="freedom",done=2},"«Свобода» захватила 2 точки.")
    expect({kind="wf_loss",f="dolg",done=3},"«Долг» потерял 3 отряда.")
    expect({kind="wf_loss",f="csky",done=11},"«Чистое небо» потеряло 11 отрядов.")
    expect({kind="wf_loss",f="army",done=21},"Военные потеряли 21 отряд.")
    expect({kind="wf_leader",f="monolith",done=12,total=24},"«Монолит» потерял 12 из 24 отрядов.")
    expect({kind="great_emission",done=95},"После выброса погибли ещё 95 бойцов.")
    expect({kind="great_emission",done=101},"После выброса погиб ещё 101 боец.")
    expect({kind="great_emission",done=112},"После выброса погибли ещё 112 бойцов.")
    print("Warfare PDA: CP1251, parties, names, number agreement and combined results passed")
end
local total=0
for id,n in pairs(counts) do print(id,n);total=total+n end
print("Warfare cases passed",total)
